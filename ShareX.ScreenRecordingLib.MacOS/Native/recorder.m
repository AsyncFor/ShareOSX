// Screen recording for ShareX.ScreenRecordingLib.MacOS: ScreenCaptureKit and AVFoundation capture, Core Image composition and
// AVAssetWriter encoding. Rectangles are desktop pixels, that is points times the scale. RecorderNative.cs declares the managed side.
// The managed recorder owns the timeline and the audio mix, and calls everything here from one thread.

#import <AVFoundation/AVFoundation.h>
#import <CoreImage/CoreImage.h>
#import <ScreenCaptureKit/ScreenCaptureKit.h>
#import <VideoToolbox/VideoToolbox.h>

#define SX_EXPORT __attribute__((visibility("default")))

static const int64_t SXRecorderTimeoutSeconds = 10;
static const int32_t SXTicksPerSecond = 10000000;
static const int32_t SXSampleRate = 48000;

typedef void (*SXAudioCallback)(void *context, int32_t source, int64_t timestamp, const float *samples, int32_t frames);

typedef struct {
    int32_t x, y, width, height; // Captured desktop area.
    int32_t outputWidth, outputHeight;
    double scale;
    uint32_t windowId;
    int32_t framesPerSecond, videoBitrate, audioBitrate;
    int32_t cursor, requireHardware, systemAudio, microphone, camera;
    int32_t cameraWidth, cameraHeight, cameraFramesPerSecond;
    int32_t cameraCircle, cameraRight, cameraBottom, cameraWidthPercent, cameraMargin;
} SXRecorderConfig;

typedef struct {
    int32_t hevc, hardware, cameraWidth, cameraHeight;
    double cameraFramesPerSecond;
    uint32_t cameraPixelFormat;
} SXRecorderInfo;

typedef struct {
    int32_t hasFrame, ended, cameraFrames, cameraFailed;
} SXRecorderState;

static void SXRecorderCopyString(NSString *value, char *buffer, int capacity) {
    if (buffer == NULL || capacity <= 0) return;
    buffer[0] = 0;
    if (value == nil) return;
    // getCString fails instead of truncating, so drop whole characters until the value fits.
    while (value.length > 0 && ![value getCString:buffer maxLength:(NSUInteger)capacity encoding:NSUTF8StringEncoding]) {
        buffer[0] = 0;
        value = [value substringToIndex:[value rangeOfComposedCharacterSequenceAtIndex:value.length - 1].location];
    }
}

static BOOL SXRecorderWait(dispatch_semaphore_t semaphore, int64_t seconds) {
    return dispatch_semaphore_wait(semaphore, dispatch_time(DISPATCH_TIME_NOW, seconds * NSEC_PER_SEC)) == 0;
}

static SCShareableContent *SXRecorderContent(NSString **error) {
    __block SCShareableContent *result = nil;
    __block NSString *failure = nil;
    dispatch_semaphore_t done = dispatch_semaphore_create(0);
    // Off screen windows too: ShareX's application entry has to be present even when its windows are hidden.
    [SCShareableContent getShareableContentExcludingDesktopWindows:NO onScreenWindowsOnly:NO
                                                 completionHandler:^(SCShareableContent *content, NSError *contentError) {
        result = content;
        failure = contentError.localizedDescription;
        dispatch_semaphore_signal(done);
    }];
    if (!SXRecorderWait(done, SXRecorderTimeoutSeconds)) {
        *error = @"Listing screen content timed out.";
        return nil;
    }
    if (result == nil) *error = failure ?: @"Screen content is unavailable.";
    return result;
}

static BOOL SXStartStream(SCStream *stream, NSString **error) {
    __block NSString *failure = nil;
    dispatch_semaphore_t done = dispatch_semaphore_create(0);
    [stream startCaptureWithCompletionHandler:^(NSError *startError) {
        failure = startError.localizedDescription;
        dispatch_semaphore_signal(done);
    }];
    if (!SXRecorderWait(done, SXRecorderTimeoutSeconds)) failure = @"Starting screen capture timed out.";
    if (failure != nil) *error = failure;
    return failure == nil;
}

static void SXStopStream(SCStream *stream) {
    if (stream == nil) return;
    dispatch_semaphore_t done = dispatch_semaphore_create(0);
    // A stream that never started or already failed reports an error here, which changes nothing.
    [stream stopCaptureWithCompletionHandler:^(NSError *stopError) { dispatch_semaphore_signal(done); }];
    SXRecorderWait(done, SXRecorderTimeoutSeconds);
}

#pragma mark Devices

static NSArray<AVCaptureDevice *> *SXDevices(bool video) {
    NSArray<AVCaptureDeviceType> *types = video
        ? @[AVCaptureDeviceTypeBuiltInWideAngleCamera, AVCaptureDeviceTypeExternal, AVCaptureDeviceTypeContinuityCamera]
        : @[AVCaptureDeviceTypeMicrophone];
    return [AVCaptureDeviceDiscoverySession discoverySessionWithDeviceTypes:types
        mediaType:video ? AVMediaTypeVideo : AVMediaTypeAudio position:AVCaptureDevicePositionUnspecified].devices;
}

static AVCaptureDevice *SXDefaultDevice(bool video) {
    return [AVCaptureDevice defaultDeviceWithMediaType:video ? AVMediaTypeVideo : AVMediaTypeAudio] ?: SXDevices(video).firstObject;
}

static NSString *SXDeviceEntry(AVCaptureDevice *device) {
    return [NSString stringWithFormat:@"%@\x1f%@", device.uniqueID, device.localizedName];
}

// Entries are "id US name", separated by RS.
SX_EXPORT void sx_capture_devices(bool video, char *buffer, int capacity) {
    @autoreleasepool {
        NSMutableArray<NSString *> *entries = [NSMutableArray array];
        for (AVCaptureDevice *device in SXDevices(video)) [entries addObject:SXDeviceEntry(device)];
        SXRecorderCopyString([entries componentsJoinedByString:@"\x1e"], buffer, capacity);
    }
}

SX_EXPORT void sx_default_capture_device(bool video, char *buffer, int capacity) {
    @autoreleasepool {
        AVCaptureDevice *device = SXDefaultDevice(video);
        SXRecorderCopyString(device != nil ? SXDeviceEntry(device) : nil, buffer, capacity);
    }
}

// Shows the permission prompt on first use and waits for the answer.
SX_EXPORT bool sx_request_media_access(bool video) {
    @autoreleasepool {
        AVMediaType type = video ? AVMediaTypeVideo : AVMediaTypeAudio;
        AVAuthorizationStatus status = [AVCaptureDevice authorizationStatusForMediaType:type];
        if (status != AVAuthorizationStatusNotDetermined) return status == AVAuthorizationStatusAuthorized;
        __block BOOL allowed = NO;
        dispatch_semaphore_t done = dispatch_semaphore_create(0);
        [AVCaptureDevice requestAccessForMediaType:type completionHandler:^(BOOL granted) {
            allowed = granted;
            dispatch_semaphore_signal(done);
        }];
        return SXRecorderWait(done, 300) && allowed;
    }
}

#pragma mark Video sources

@class SXRecorder;

@interface SXRecorder : NSObject <SCStreamOutput, SCStreamDelegate, AVCaptureVideoDataOutputSampleBufferDelegate,
    AVCaptureAudioDataOutputSampleBufferDelegate>
- (void)streamStopped:(NSError *)error;
@end

// One captured display or window, drawn at its offset in the recording.
@interface SXVideoSource : NSObject <SCStreamOutput, SCStreamDelegate> {
    CVPixelBufferRef _latest;
}
@property(nonatomic) SCStream *stream;
@property(nonatomic, weak) SXRecorder *owner;
@property(nonatomic) int offsetX, offsetY;
@end

@implementation SXVideoSource

- (void)dealloc { CVPixelBufferRelease(_latest); }

- (CVPixelBufferRef)copyFrame CF_RETURNS_RETAINED {
    @synchronized (self) { return CVPixelBufferRetain(_latest); }
}

- (void)stream:(SCStream *)stream didOutputSampleBuffer:(CMSampleBufferRef)sampleBuffer ofType:(SCStreamOutputType)type {
    if (type != SCStreamOutputTypeScreen) return;
    CFArrayRef attachments = CMSampleBufferGetSampleAttachmentsArray(sampleBuffer, false);
    if (attachments == NULL || CFArrayGetCount(attachments) == 0) return;
    NSDictionary *info = (__bridge NSDictionary *)CFArrayGetValueAtIndex(attachments, 0);
    NSInteger status = [info[SCStreamFrameInfoStatus] integerValue];
    // A static screen produces only idle notifications, without an image. The last frame stays current.
    if (status != SCFrameStatusComplete && status != SCFrameStatusStarted) return;
    CVPixelBufferRef buffer = CMSampleBufferGetImageBuffer(sampleBuffer);
    if (buffer == NULL) return;
    @synchronized (self) {
        CVPixelBufferRetain(buffer);
        CVPixelBufferRelease(_latest);
        _latest = buffer;
    }
}

- (void)stream:(SCStream *)stream didStopWithError:(NSError *)error { [self.owner streamStopped:error]; }

@end

#pragma mark Recorder

@implementation SXRecorder {
    @public
    SXRecorderConfig _config;
    SXAudioCallback _audioCallback;
    void *_audioContext;
    NSString *_failure;
    NSString *_cameraFailure;
    // Windows of this process that belong in the recording, such as the mouse highlighter.
    NSSet<NSNumber *> *_includedWindows;
    BOOL _ended;
    int32_t _cameraFrames;

    dispatch_queue_t _videoQueue, _audioQueue, _microphoneQueue, _cameraQueue;
    NSMutableArray<SXVideoSource *> *_sources;
    SCStream *_audioStream;

    AVCaptureSession *_microphoneSession;
    AVCaptureSession *_cameraSession;
    AVCaptureVideoDataOutput *_cameraOutput;
    AVCaptureDevice *_cameraDevice;
    AVCaptureDeviceFormat *_cameraFormat;
    CMTime _cameraFrameDuration;
    CVPixelBufferRef _cameraLatest;
    NSMutableArray *_observers;

    AVAssetWriter *_writer;
    AVAssetWriterInput *_videoInput;
    AVAssetWriterInput *_audioInput;
    AVAssetWriterInputPixelBufferAdaptor *_adaptor;
    CMAudioFormatDescriptionRef _audioFormat;
    BOOL _sessionStarted;
    BOOL _videoEnded;

    CIContext *_imageContext;
    CVPixelBufferPoolRef _pool;
}

- (instancetype)init {
    self = [super init];
    if (self != nil) {
        _videoQueue = dispatch_queue_create("ShareX.Recorder.Video", DISPATCH_QUEUE_SERIAL);
        _audioQueue = dispatch_queue_create("ShareX.Recorder.SystemAudio", DISPATCH_QUEUE_SERIAL);
        _microphoneQueue = dispatch_queue_create("ShareX.Recorder.Microphone", DISPATCH_QUEUE_SERIAL);
        _cameraQueue = dispatch_queue_create("ShareX.Recorder.Camera", DISPATCH_QUEUE_SERIAL);
        _sources = [NSMutableArray array];
        _observers = [NSMutableArray array];
    }
    return self;
}

- (void)dealloc {
    CVPixelBufferRelease(_cameraLatest);
    CVPixelBufferPoolRelease(_pool);
    if (_audioFormat != NULL) CFRelease(_audioFormat);
}

- (void)fail:(NSString *)message {
    @synchronized (self) { if (_failure == nil) _failure = message; }
}

- (void)failCamera:(NSString *)message {
    @synchronized (self) { if (_cameraFailure == nil) _cameraFailure = message; }
}

- (void)streamStopped:(NSError *)error {
    // "Stop sharing" in the menu bar is a request to finish, not a failure.
    if (error.code == SCStreamErrorUserStopped) {
        @synchronized (self) { _ended = YES; }
    } else {
        [self fail:[NSString stringWithFormat:@"macOS stopped the screen capture: %@", error.localizedDescription]];
    }
}

#pragma mark Screen and system audio

- (NSArray<NSDictionary *> *)captureTargets:(SCShareableContent *)content error:(NSString **)error {
    if (_config.windowId != 0) {
        for (SCWindow *window in content.windows) {
            if (window.windowID != _config.windowId) continue;
            return @[@{@"filter": [[SCContentFilter alloc] initWithDesktopIndependentWindow:window],
                       @"area": [NSValue valueWithRect:NSMakeRect(0, 0, _config.width, _config.height)],
                       @"source": [NSValue valueWithRect:NSZeroRect]}];
        }
        *error = @"The window is no longer available.";
        return nil;
    }
    NSMutableArray<SCRunningApplication *> *excluded = [NSMutableArray array];
    pid_t process = getpid();
    for (SCRunningApplication *application in content.applications)
        if (application.processID == process) [excluded addObject:application];
    NSMutableArray<SCWindow *> *recorded = [NSMutableArray array];
    for (SCWindow *window in content.windows)
        if (window.owningApplication.processID == process && [_includedWindows containsObject:@(window.windowID)]) [recorded addObject:window];

    NSMutableArray<NSDictionary *> *targets = [NSMutableArray array];
    double scale = _config.scale;
    CGRect region = CGRectMake(_config.x, _config.y, _config.width, _config.height);
    for (SCDisplay *display in content.displays) {
        CGRect frame = display.frame;
        double left = round(frame.origin.x * scale), top = round(frame.origin.y * scale);
        CGRect pixels = CGRectMake(left, top, round(CGRectGetMaxX(frame) * scale) - left, round(CGRectGetMaxY(frame) * scale) - top);
        CGRect area = CGRectIntersection(pixels, region);
        if (CGRectIsEmpty(area)) continue;
        NSRect source = NSMakeRect((area.origin.x - pixels.origin.x) / scale, (area.origin.y - pixels.origin.y) / scale,
            area.size.width / scale, area.size.height / scale);
        [targets addObject:@{
            @"filter": [[SCContentFilter alloc] initWithDisplay:display excludingApplications:excluded exceptingWindows:recorded],
            @"area": [NSValue valueWithRect:NSMakeRect(area.origin.x - region.origin.x, area.origin.y - region.origin.y,
                area.size.width, area.size.height)],
            @"source": [NSValue valueWithRect:source]}];
    }
    if (targets.count == 0) {
        *error = @"The recording region is outside every display.";
        return nil;
    }
    return targets;
}

// A region spanning displays gets one stream per display; they are composed into the output frame.
- (BOOL)startVideo:(SCShareableContent *)content error:(NSString **)error {
    NSArray<NSDictionary *> *targets = [self captureTargets:content error:error];
    if (targets == nil) return NO;
    for (NSDictionary *target in targets) {
        NSRect area = [target[@"area"] rectValue];
        NSRect sourceRect = [target[@"source"] rectValue];
        SCStreamConfiguration *configuration = [SCStreamConfiguration new];
        configuration.width = (size_t)area.size.width;
        configuration.height = (size_t)area.size.height;
        configuration.minimumFrameInterval = CMTimeMake(1, _config.framesPerSecond);
        configuration.pixelFormat = kCVPixelFormatType_32BGRA;
        configuration.colorSpaceName = kCGColorSpaceSRGB;
        configuration.showsCursor = _config.cursor != 0;
        // Room for the frame kept current while the encoder still holds earlier ones.
        configuration.queueDepth = 8;
        configuration.captureResolution = SCCaptureResolutionBest;
        configuration.backgroundColor = CGColorGetConstantColor(kCGColorBlack);
        if (_config.windowId != 0) configuration.ignoreShadowsSingleWindow = YES;
        else configuration.sourceRect = sourceRect;

        SXVideoSource *source = [SXVideoSource new];
        source.owner = self;
        source.offsetX = (int)area.origin.x;
        source.offsetY = (int)area.origin.y;
        source.stream = [[SCStream alloc] initWithFilter:target[@"filter"] configuration:configuration delegate:source];
        NSError *outputError = nil;
        if (![source.stream addStreamOutput:source type:SCStreamOutputTypeScreen sampleHandlerQueue:_videoQueue error:&outputError]) {
            *error = outputError.localizedDescription ?: @"Screen capture output is unavailable.";
            return NO;
        }
        [_sources addObject:source];
        if (!SXStartStream(source.stream, error)) return NO;
    }
    return YES;
}

- (void)stopVideo {
    for (SXVideoSource *source in _sources) SXStopStream(source.stream);
    dispatch_sync(_videoQueue, ^{});
    [_sources removeAllObjects];
}

// System audio has its own stream: a window filter would only record that window's application, and moving the
// recording region must not interrupt the sound.
- (BOOL)startSystemAudio:(SCShareableContent *)content error:(NSString **)error {
    SCDisplay *display = content.displays.firstObject;
    if (display == nil) {
        *error = @"No display is available.";
        return NO;
    }
    SCStreamConfiguration *configuration = [SCStreamConfiguration new];
    configuration.width = 2;
    configuration.height = 2;
    configuration.minimumFrameInterval = CMTimeMake(1, 1);
    configuration.capturesAudio = YES;
    configuration.sampleRate = SXSampleRate;
    configuration.channelCount = 2;
    SCStream *stream = [[SCStream alloc] initWithFilter:[[SCContentFilter alloc] initWithDisplay:display excludingWindows:@[]]
        configuration:configuration delegate:self];
    NSError *outputError = nil;
    // The unused screen output keeps ScreenCaptureKit from logging every dropped frame.
    if (![stream addStreamOutput:self type:SCStreamOutputTypeScreen sampleHandlerQueue:_audioQueue error:&outputError] ||
        ![stream addStreamOutput:self type:SCStreamOutputTypeAudio sampleHandlerQueue:_audioQueue error:&outputError]) {
        *error = outputError.localizedDescription ?: @"Audio capture output is unavailable.";
        return NO;
    }
    if (!SXStartStream(stream, error)) return NO;
    _audioStream = stream;
    return YES;
}

- (void)stream:(SCStream *)stream didOutputSampleBuffer:(CMSampleBufferRef)sampleBuffer ofType:(SCStreamOutputType)type {
    if (type == SCStreamOutputTypeAudio) [self deliverAudio:sampleBuffer source:0 clock:NULL];
}

- (void)stream:(SCStream *)stream didStopWithError:(NSError *)error { [self streamStopped:error]; }

// Hands interleaved stereo float to the managed mixer, stamped with host time.
- (void)deliverAudio:(CMSampleBufferRef)sample source:(int32_t)source clock:(CMClockRef)clock {
    CMFormatDescriptionRef description = CMSampleBufferGetFormatDescription(sample);
    const AudioStreamBasicDescription *format = description != NULL ? CMAudioFormatDescriptionGetStreamBasicDescription(description) : NULL;
    CMItemCount frames = CMSampleBufferGetNumSamples(sample);
    if (_audioCallback == NULL || format == NULL || frames <= 0) return;
    if (format->mFormatID != kAudioFormatLinearPCM || !(format->mFormatFlags & kAudioFormatFlagIsFloat) || format->mBitsPerChannel != 32) {
        [self fail:@"The audio device delivered an unsupported sample format."];
        return;
    }
    struct { AudioBufferList list; AudioBuffer more[15]; } buffers;
    CMBlockBufferRef block = NULL;
    // The size has to be exact: a list with room for more buffers is refused as well.
    size_t size = 0;
    OSStatus status = CMSampleBufferGetAudioBufferListWithRetainedBlockBuffer(sample, &size, NULL, 0, NULL, NULL, 0, NULL);
    if (status == noErr && size > sizeof(buffers)) status = kCMSampleBufferError_ArrayTooSmall;
    if (status == noErr) status = CMSampleBufferGetAudioBufferListWithRetainedBlockBuffer(sample, NULL, &buffers.list, size, NULL, NULL,
        kCMSampleBufferFlag_AudioBufferList_Assure16ByteAlignment, &block);
    if (status != noErr) {
        [self fail:[NSString stringWithFormat:@"The recorded audio could not be read (error %d).", (int)status]];
        return;
    }
    BOOL planar = (format->mFormatFlags & kAudioFormatFlagIsNonInterleaved) != 0;
    UInt32 channels = format->mChannelsPerFrame;
    const AudioBuffer *planes = buffers.list.mBuffers;
    const float *left = planes[0].mData;
    const float *right = channels < 2 ? left : planar ? planes[1].mData : left + 1;
    CMItemCount stride = planar ? 1 : channels;
    NSMutableData *data = [NSMutableData dataWithLength:(NSUInteger)frames * 2 * sizeof(float)];
    float *stereo = data.mutableBytes;
    for (CMItemCount i = 0; i < frames; i++) {
        stereo[i * 2] = left[i * stride];
        stereo[i * 2 + 1] = right[i * stride];
    }
    CFRelease(block);
    CMTime time = CMSampleBufferGetPresentationTimeStamp(sample);
    if (clock != NULL) time = CMSyncConvertTime(time, clock, CMClockGetHostTimeClock());
    time = CMTimeConvertScale(time, SXTicksPerSecond, kCMTimeRoundingMethod_RoundHalfAwayFromZero);
    _audioCallback(_audioContext, source, time.value, stereo, (int32_t)frames);
}

#pragma mark Microphone and camera

- (void)observeSession:(AVCaptureSession *)session device:(AVCaptureDevice *)device camera:(BOOL)camera {
    __weak SXRecorder *weakSelf = self;
    void (^report)(NSString *) = ^(NSString *reason) {
        if (camera) [weakSelf failCamera:[NSString stringWithFormat:@"The camera failed: %@", reason]];
        else [weakSelf fail:[NSString stringWithFormat:@"Microphone capture failed: %@", reason]];
    };
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    [_observers addObject:[center addObserverForName:AVCaptureSessionRuntimeErrorNotification object:session queue:nil
        usingBlock:^(NSNotification *notification) {
            report([notification.userInfo[AVCaptureSessionErrorKey] localizedDescription] ?: @"unknown error");
        }]];
    [_observers addObject:[center addObserverForName:AVCaptureDeviceWasDisconnectedNotification object:device queue:nil
        usingBlock:^(NSNotification *notification) { report(@"the device was disconnected."); }]];
}

- (BOOL)openMicrophone:(NSString *)identifier error:(NSString **)error {
    AVCaptureDevice *device = identifier.length > 0 ? [AVCaptureDevice deviceWithUniqueID:identifier] : SXDefaultDevice(false);
    if (device == nil) {
        *error = identifier.length > 0 ? @"The selected microphone is unavailable. Select another microphone or turn off microphone recording."
            : @"No microphone is available. Connect a microphone or turn off microphone recording.";
        return NO;
    }
    NSError *inputError = nil;
    AVCaptureDeviceInput *input = [AVCaptureDeviceInput deviceInputWithDevice:device error:&inputError];
    AVCaptureSession *session = [AVCaptureSession new];
    AVCaptureAudioDataOutput *output = [AVCaptureAudioDataOutput new];
    if (input == nil || ![session canAddInput:input] || ![session canAddOutput:output]) {
        *error = [NSString stringWithFormat:@"The microphone could not be opened. %@", inputError.localizedDescription ?: @""];
        return NO;
    }
    const AudioStreamBasicDescription *native = CMAudioFormatDescriptionGetStreamBasicDescription(device.activeFormat.formatDescription);
    // Mono stays mono here and is copied to both channels afterwards; a converter would fill only one.
    int channels = native != NULL && native->mChannelsPerFrame == 1 ? 1 : 2;
    output.audioSettings = @{
        AVFormatIDKey: @(kAudioFormatLinearPCM),
        AVSampleRateKey: @(SXSampleRate),
        AVNumberOfChannelsKey: @(channels),
        AVLinearPCMBitDepthKey: @32,
        AVLinearPCMIsFloatKey: @YES,
        AVLinearPCMIsBigEndianKey: @NO,
        AVLinearPCMIsNonInterleaved: @NO
    };
    [output setSampleBufferDelegate:self queue:_microphoneQueue];
    [session addInput:input];
    [session addOutput:output];
    _microphoneSession = session;
    [self observeSession:session device:device camera:NO];
    return YES;
}

- (BOOL)openCamera:(NSString *)identifier info:(SXRecorderInfo *)info error:(NSString **)error {
    AVCaptureDevice *device = identifier.length > 0 ? [AVCaptureDevice deviceWithUniqueID:identifier] : SXDefaultDevice(true);
    if (device == nil) {
        *error = identifier.length > 0 ? @"The selected camera is unavailable. Select another camera or turn off the camera overlay."
            : @"No camera is available. Connect a camera or turn off the camera overlay.";
        return NO;
    }
    NSError *inputError = nil;
    AVCaptureDeviceInput *input = [AVCaptureDeviceInput deviceInputWithDevice:device error:&inputError];
    AVCaptureSession *session = [AVCaptureSession new];
    AVCaptureVideoDataOutput *output = [AVCaptureVideoDataOutput new];
    output.videoSettings = @{(__bridge NSString *)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_32BGRA)};
    output.alwaysDiscardsLateVideoFrames = YES;
    if (input == nil || ![session canAddInput:input] || ![session canAddOutput:output]) {
        *error = [NSString stringWithFormat:@"The camera could not be opened. %@", inputError.localizedDescription ?: @""];
        return NO;
    }
    [output setSampleBufferDelegate:self queue:_cameraQueue];
    [session addInput:input];
    [session addOutput:output];

    double width = _config.cameraWidth, height = _config.cameraHeight, rate = _config.cameraFramesPerSecond;
    double best = INFINITY, bestRate = 0;
    for (AVCaptureDeviceFormat *format in device.formats) {
        CMVideoDimensions size = CMVideoFormatDescriptionGetDimensions(format.formatDescription);
        if (size.width < 2 || size.height < 2 || size.width > 4096 || size.height > 4096) continue;
        for (AVFrameRateRange *range in format.videoSupportedFrameRateRanges) {
            double available = MIN(MAX(rate, range.minFrameRate), range.maxFrameRate);
            double score = fabs(log(size.width * (double)size.height / (width * height))) * 2 +
                fabs((double)size.width / size.height - width / height) + fabs(available - rate) / rate;
            if (score >= best) continue;
            best = score;
            bestRate = available;
            _cameraFormat = format;
            // The device rejects durations outside its ranges, so use the range's own values at the limits.
            _cameraFrameDuration = available == range.maxFrameRate ? range.minFrameDuration :
                available == range.minFrameRate ? range.maxFrameDuration : CMTimeMake(1, _config.cameraFramesPerSecond);
        }
    }
    if (_cameraFormat == nil) {
        *error = @"The camera did not provide a supported capture mode.";
        return NO;
    }
    CMVideoDimensions size = CMVideoFormatDescriptionGetDimensions(_cameraFormat.formatDescription);
    info->cameraWidth = size.width;
    info->cameraHeight = size.height;
    info->cameraFramesPerSecond = bestRate;
    info->cameraPixelFormat = CMFormatDescriptionGetMediaSubType(_cameraFormat.formatDescription);
    _cameraSession = session;
    _cameraOutput = output;
    _cameraDevice = device;
    [self observeSession:session device:device camera:YES];
    return YES;
}

- (BOOL)startCamera:(NSString **)error {
    NSError *lockError = nil;
    // The session replaces the format with its preset unless the device stays locked while it starts.
    BOOL locked = [_cameraDevice lockForConfiguration:&lockError];
    if (locked) {
        _cameraDevice.activeFormat = _cameraFormat;
        _cameraDevice.activeVideoMinFrameDuration = _cameraFrameDuration;
    }
    [_cameraSession startRunning];
    if (locked) [_cameraDevice unlockForConfiguration];
    if (_cameraSession.isRunning) return YES;
    *error = @"The camera could not be started. Check whether another application is using it.";
    return NO;
}

- (void)captureOutput:(AVCaptureOutput *)output didOutputSampleBuffer:(CMSampleBufferRef)sampleBuffer
       fromConnection:(AVCaptureConnection *)connection {
    if (output == _cameraOutput) {
        CVPixelBufferRef buffer = CMSampleBufferGetImageBuffer(sampleBuffer);
        if (buffer == NULL) return;
        @synchronized (self) {
            CVPixelBufferRetain(buffer);
            CVPixelBufferRelease(_cameraLatest);
            _cameraLatest = buffer;
            _cameraFrames++;
        }
    } else {
        [self deliverAudio:sampleBuffer source:1 clock:_microphoneSession.synchronizationClock];
    }
}

- (void)stopCamera {
    [_cameraSession stopRunning];
    dispatch_sync(_cameraQueue, ^{});
    @synchronized (self) {
        CVPixelBufferRelease(_cameraLatest);
        _cameraLatest = NULL;
    }
    _cameraSession = nil;
}

- (BOOL)start:(NSString **)error warning:(NSString **)warning {
    if (_cameraSession != nil && ![self startCamera:error]) return NO;
    if (_microphoneSession != nil) {
        [_microphoneSession startRunning];
        if (!_microphoneSession.isRunning) {
            *error = @"The microphone could not be started.";
            return NO;
        }
    }
    SCShareableContent *content = SXRecorderContent(error);
    if (content == nil) return NO;
    NSString *audioError = nil;
    if (_config.systemAudio && ![self startSystemAudio:content error:&audioError])
        *warning = [NSString stringWithFormat:@"System audio is not available, recording without it. %@", audioError];
    // Last, so that the first frame is current when the timeline starts.
    return [self startVideo:content error:error];
}

- (void)stopCapture {
    [self stopVideo];
    SXStopStream(_audioStream);
    _audioStream = nil;
    dispatch_sync(_audioQueue, ^{});
    [_microphoneSession stopRunning];
    _microphoneSession = nil;
    dispatch_sync(_microphoneQueue, ^{});
    [self stopCamera];
    for (id observer in _observers) [NSNotificationCenter.defaultCenter removeObserver:observer];
    [_observers removeAllObjects];
    _audioCallback = NULL;
}

#pragma mark Composition

- (CIImage *)addCamera:(CVPixelBufferRef)buffer to:(CIImage *)canvas {
    int width = _config.outputWidth, height = _config.outputHeight;
    int imageWidth = (int)CVPixelBufferGetWidth(buffer), imageHeight = (int)CVPixelBufferGetHeight(buffer);
    int margin = MIN(_config.cameraMargin, MAX(0, MIN(width, height) / 2 - 1));
    int availableWidth = width - margin * 2, availableHeight = height - margin * 2;
    int tileWidth = MIN(MAX(width * _config.cameraWidthPercent / 100, 2), availableWidth);
    BOOL circle = _config.cameraCircle != 0;
    int tileHeight = circle ? tileWidth : MAX(2, (int)((int64_t)tileWidth * imageHeight / imageWidth));
    if (tileHeight > availableHeight) {
        tileHeight = availableHeight;
        tileWidth = circle ? tileHeight : MIN(MAX((int)((int64_t)tileHeight * imageWidth / imageHeight), 2), availableWidth);
    }
    int x = _config.cameraRight ? width - margin - tileWidth : margin;
    // Core Image has a bottom-left origin.
    int y = _config.cameraBottom ? margin : height - margin - tileHeight;

    CIImage *image = [CIImage imageWithCVPixelBuffer:buffer options:@{kCIImageColorSpace: [NSNull null]}];
    int side = MIN(imageWidth, imageHeight);
    CGRect crop = circle ? CGRectMake((imageWidth - side) / 2, (imageHeight - side) / 2, side, side)
        : CGRectMake(0, 0, imageWidth, imageHeight);
    double scaleX = tileWidth / crop.size.width, scaleY = tileHeight / crop.size.height;
    image = [[image imageByCroppingToRect:crop] imageByApplyingTransform:
        CGAffineTransformMake(scaleX, 0, 0, scaleY, x - crop.origin.x * scaleX, y - crop.origin.y * scaleY)];
    if (!circle) return [image imageByCompositingOverImage:canvas];

    CIFilter *gradient = [CIFilter filterWithName:@"CIRadialGradient" withInputParameters:@{
        kCIInputCenterKey: [CIVector vectorWithX:x + tileWidth / 2.0 Y:y + tileHeight / 2.0],
        @"inputRadius0": @(tileWidth / 2.0 - 1),
        @"inputRadius1": @(tileWidth / 2.0),
        @"inputColor0": [CIColor whiteColor],
        @"inputColor1": [CIColor clearColor]
    }];
    CIImage *mask = [gradient.outputImage imageByCroppingToRect:CGRectMake(x, y, tileWidth, tileHeight)];
    return [image imageByApplyingFilter:@"CIBlendWithAlphaMask"
                    withInputParameters:@{kCIInputBackgroundImageKey: canvas, kCIInputMaskImageKey: mask}];
}

- (CVPixelBufferRef)copyCurrentFrame:(NSString **)error CF_RETURNS_RETAINED {
    int width = _config.outputWidth, height = _config.outputHeight;
    CVPixelBufferRef camera = NULL;
    @synchronized (self) { camera = CVPixelBufferRetain(_cameraLatest); }
    if (camera == NULL && _sources.count == 1 && _sources[0].offsetX == 0 && _sources[0].offsetY == 0) {
        CVPixelBufferRef frame = [_sources[0] copyFrame];
        if (frame != NULL && CVPixelBufferGetWidth(frame) == (size_t)width && CVPixelBufferGetHeight(frame) == (size_t)height) return frame;
        CVPixelBufferRelease(frame);
    }

    CVPixelBufferRef output = NULL;
    if (_pool == NULL) {
        NSDictionary *attributes = @{
            (__bridge NSString *)kCVPixelBufferPixelFormatTypeKey: @(kCVPixelFormatType_32BGRA),
            (__bridge NSString *)kCVPixelBufferWidthKey: @(width),
            (__bridge NSString *)kCVPixelBufferHeightKey: @(height),
            (__bridge NSString *)kCVPixelBufferIOSurfacePropertiesKey: @{}
        };
        CVPixelBufferPoolCreate(NULL, NULL, (__bridge CFDictionaryRef)attributes, &_pool);
        _imageContext = [CIContext contextWithOptions:@{kCIContextWorkingColorSpace: [NSNull null], kCIContextCacheIntermediates: @NO}];
    }
    if (_pool == NULL || CVPixelBufferPoolCreatePixelBuffer(NULL, _pool, &output) != kCVReturnSuccess) {
        CVPixelBufferRelease(camera);
        *error = @"Unable to allocate a video frame.";
        return NULL;
    }
    CGRect bounds = CGRectMake(0, 0, width, height);
    CIImage *canvas = [[CIImage imageWithColor:[CIColor blackColor]] imageByCroppingToRect:bounds];
    for (SXVideoSource *source in _sources) {
        CVPixelBufferRef frame = [source copyFrame];
        if (frame == NULL) continue;
        CVBufferPropagateAttachments(frame, output);
        CIImage *image = [CIImage imageWithCVPixelBuffer:frame options:@{kCIImageColorSpace: [NSNull null]}];
        image = [image imageByApplyingTransform:CGAffineTransformMakeTranslation(source.offsetX,
            height - source.offsetY - (int)CVPixelBufferGetHeight(frame))];
        canvas = [image imageByCompositingOverImage:canvas];
        CVPixelBufferRelease(frame);
    }
    if (camera != NULL) canvas = [self addCamera:camera to:canvas];
    [_imageContext render:canvas toCVPixelBuffer:output bounds:bounds colorSpace:NULL];
    CVPixelBufferRelease(camera);
    return output;
}

#pragma mark Encoding

static bool SXHasHardwareEncoder(CMVideoCodecType codec, int width, int height) {
    VTCompressionSessionRef session = NULL;
    NSDictionary *specification = @{(__bridge NSString *)kVTVideoEncoderSpecification_RequireHardwareAcceleratedVideoEncoder: @YES};
    if (VTCompressionSessionCreate(NULL, width, height, codec, (__bridge CFDictionaryRef)specification, NULL, NULL, NULL, NULL,
            &session) != noErr) return false;
    bool usable = VTCompressionSessionPrepareToEncodeFrames(session) == noErr;
    VTCompressionSessionInvalidate(session);
    CFRelease(session);
    return usable;
}

- (BOOL)openWriter:(NSString *)path info:(SXRecorderInfo *)info error:(NSString **)error {
    int width = _config.outputWidth, height = _config.outputHeight;
    BOOL hardwareOnly = _config.requireHardware != 0;
    // H.264 wherever its level limits allow, since everything plays it. Larger recordings need HEVC.
    BOOL fitsH264 = width <= 4096 && height <= 4096 && (int64_t)width * height <= 4096 * 2304;
    BOOL hardware = fitsH264 && SXHasHardwareEncoder(kCMVideoCodecType_H264, width, height);
    BOOL hevc = !hardware && (!fitsH264 || hardwareOnly);
    if (hevc) hardware = SXHasHardwareEncoder(kCMVideoCodecType_HEVC, width, height);
    if (hardwareOnly && !hardware) {
        *error = [NSString stringWithFormat:@"No hardware video encoder supports a %d × %d recording. Record a smaller region or "
            "turn off the hardware encoder requirement.", width, height];
        return NO;
    }

    NSMutableDictionary *compression = [@{
        AVVideoAverageBitRateKey: @(_config.videoBitrate),
        AVVideoExpectedSourceFrameRateKey: @(_config.framesPerSecond),
        AVVideoMaxKeyFrameIntervalDurationKey: @2,
        AVVideoAllowFrameReorderingKey: @NO
    } mutableCopy];
    if (!hevc) compression[AVVideoProfileLevelKey] = AVVideoProfileLevelH264HighAutoLevel;
    NSString *requirement = hardwareOnly ? (__bridge NSString *)kVTVideoEncoderSpecification_RequireHardwareAcceleratedVideoEncoder
        : (__bridge NSString *)kVTVideoEncoderSpecification_EnableHardwareAcceleratedVideoEncoder;
    NSDictionary *video = @{
        AVVideoCodecKey: hevc ? AVVideoCodecTypeHEVC : AVVideoCodecTypeH264,
        AVVideoWidthKey: @(width),
        AVVideoHeightKey: @(height),
        AVVideoColorPropertiesKey: @{
            AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2,
            AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2,
            AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2
        },
        AVVideoCompressionPropertiesKey: compression,
        AVVideoEncoderSpecificationKey: @{requirement: @YES}
    };
    NSDictionary *audio = @{
        AVFormatIDKey: @(kAudioFormatMPEG4AAC),
        AVSampleRateKey: @(SXSampleRate),
        AVNumberOfChannelsKey: @2,
        AVEncoderBitRateKey: @(_config.audioBitrate)
    };

    NSError *writerError = nil;
    _writer = [AVAssetWriter assetWriterWithURL:[NSURL fileURLWithPath:path] fileType:AVFileTypeMPEG4 error:&writerError];
    if (_writer == nil || ![_writer canApplyOutputSettings:video forMediaType:AVMediaTypeVideo]) {
        *error = writerError.localizedDescription ?: @"The video encoder rejected the recording settings.";
        return NO;
    }
    _videoInput = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeVideo outputSettings:video];
    _videoInput.expectsMediaDataInRealTime = YES;
    _adaptor = [AVAssetWriterInputPixelBufferAdaptor assetWriterInputPixelBufferAdaptorWithAssetWriterInput:_videoInput
        sourcePixelBufferAttributes:nil];
    if (![_writer canAddInput:_videoInput]) {
        *error = @"The video encoder rejected the recording settings.";
        return NO;
    }
    [_writer addInput:_videoInput];
    if (_config.systemAudio || _config.microphone) {
        _audioInput = [AVAssetWriterInput assetWriterInputWithMediaType:AVMediaTypeAudio outputSettings:audio];
        _audioInput.expectsMediaDataInRealTime = YES;
        if (![_writer canAddInput:_audioInput]) {
            *error = @"The audio encoder rejected the recording settings.";
            return NO;
        }
        [_writer addInput:_audioInput];
        AudioStreamBasicDescription pcm = {
            .mSampleRate = SXSampleRate, .mFormatID = kAudioFormatLinearPCM,
            .mFormatFlags = kAudioFormatFlagIsSignedInteger | kAudioFormatFlagIsPacked,
            .mBytesPerPacket = 4, .mFramesPerPacket = 1, .mBytesPerFrame = 4, .mChannelsPerFrame = 2, .mBitsPerChannel = 16
        };
        CMAudioFormatDescriptionCreate(NULL, &pcm, 0, NULL, 0, NULL, NULL, &_audioFormat);
    }
    if (![_writer startWriting]) {
        *error = _writer.error.localizedDescription ?: @"The output file could not be created.";
        return NO;
    }
    info->hevc = hevc;
    info->hardware = hardware;
    return YES;
}

- (NSString *)writerError {
    return [NSString stringWithFormat:@"Video encoding failed. %@", _writer.error.localizedDescription ?: @""];
}

- (void)startSession {
    if (_sessionStarted) return;
    [_writer startSessionAtSourceTime:kCMTimeZero];
    _sessionStarted = YES;
}

- (int)writeVideo:(int64_t)frame error:(NSString **)error {
    if (_writer.status != AVAssetWriterStatusWriting) {
        *error = [self writerError];
        return -1;
    }
    [self startSession];
    if (!_videoInput.readyForMoreMediaData) return 0;
    CVPixelBufferRef buffer = [self copyCurrentFrame:error];
    if (buffer == NULL) return -1;
    BOOL appended = [_adaptor appendPixelBuffer:buffer withPresentationTime:CMTimeMake(frame, _config.framesPerSecond)];
    CVPixelBufferRelease(buffer);
    if (!appended) *error = [self writerError];
    return appended ? 1 : -1;
}

- (BOOL)writeAudio:(const int16_t *)samples frames:(int32_t)frames at:(int64_t)firstFrame error:(NSString **)error {
    [self startSession];
    size_t length = (size_t)frames * 4;
    CMBlockBufferRef block = NULL;
    CMSampleBufferRef sample = NULL;
    OSStatus status = CMBlockBufferCreateWithMemoryBlock(NULL, NULL, length, NULL, NULL, 0, length,
        kCMBlockBufferAssureMemoryNowFlag, &block);
    if (status == noErr) status = CMBlockBufferReplaceDataBytes(samples, block, 0, length);
    if (status == noErr) status = CMAudioSampleBufferCreateReadyWithPacketDescriptions(NULL, block, _audioFormat, frames,
        CMTimeMake(firstFrame, SXSampleRate), NULL, &sample);
    BOOL appended = status == noErr && [_audioInput appendSampleBuffer:sample];
    if (sample != NULL) CFRelease(sample);
    if (block != NULL) CFRelease(block);
    if (!appended) *error = [self writerError];
    return appended;
}

- (void)endVideo {
    if (_videoEnded || _writer.status != AVAssetWriterStatusWriting) return;
    [_videoInput markAsFinished];
    _videoEnded = YES;
}

- (BOOL)finish:(int64_t)durationTicks error:(NSString **)error {
    if (_writer.status != AVAssetWriterStatusWriting) {
        *error = [self writerError];
        return NO;
    }
    [_writer endSessionAtSourceTime:CMTimeMake(durationTicks, SXTicksPerSecond)];
    [self endVideo];
    [_audioInput markAsFinished];
    dispatch_semaphore_t done = dispatch_semaphore_create(0);
    [_writer finishWritingWithCompletionHandler:^{ dispatch_semaphore_signal(done); }];
    if (!SXRecorderWait(done, 120)) {
        *error = @"Finalizing the recording timed out.";
        return NO;
    }
    if (_writer.status == AVAssetWriterStatusCompleted) return YES;
    *error = [self writerError];
    return NO;
}

- (void)close {
    [self stopCapture];
    if (_writer.status == AVAssetWriterStatusWriting) [_writer cancelWriting];
}

@end

#pragma mark Exports

static SXRecorder *SXFromHandle(void *handle) { return (__bridge SXRecorder *)handle; }

// Opens the devices and the output file without starting capture. path is NULL when frames are only copied out for GIF.
SX_EXPORT void *sx_recorder_create(const SXRecorderConfig *config, const char *path, const char *microphoneId, const char *cameraId,
    SXAudioCallback audioCallback, void *audioContext, SXRecorderInfo *info, char *cameraName, int cameraNameCapacity,
    char *errorBuffer, int errorCapacity) {
    @autoreleasepool {
        NSString *error = nil;
        SXRecorder *recorder = [SXRecorder new];
        recorder->_config = *config;
        recorder->_audioCallback = audioCallback;
        recorder->_audioContext = audioContext;
        memset(info, 0, sizeof(*info));
        @try {
            SCShareableContent *content = SXRecorderContent(&error);
            BOOL ready = content != nil && [recorder captureTargets:content error:&error] != nil;
            if (ready && config->microphone) ready = [recorder openMicrophone:microphoneId != NULL ? @(microphoneId) : nil error:&error];
            if (ready && config->camera) {
                ready = [recorder openCamera:cameraId != NULL ? @(cameraId) : nil info:info error:&error];
                SXRecorderCopyString(recorder->_cameraDevice.localizedName, cameraName, cameraNameCapacity);
            }
            if (ready && path != NULL) ready = [recorder openWriter:@(path) info:info error:&error];
            if (ready) return (__bridge_retained void *)recorder;
        } @catch (NSException *exception) {
            error = exception.reason ?: exception.name;
        }
        [recorder close];
        SXRecorderCopyString(error ?: @"The recorder could not be initialized.", errorBuffer, errorCapacity);
        return NULL;
    }
}

SX_EXPORT bool sx_recorder_start(void *handle, const uint32_t *includedWindows, int32_t includedWindowCount,
    char *warningBuffer, int warningCapacity, char *errorBuffer, int errorCapacity) {
    @autoreleasepool {
        NSString *error = nil, *warning = nil;
        BOOL started = NO;
        NSMutableSet<NSNumber *> *included = [NSMutableSet set];
        for (int32_t i = 0; i < includedWindowCount; i++) [included addObject:@(includedWindows[i])];
        SXFromHandle(handle)->_includedWindows = included;
        @try {
            started = [SXFromHandle(handle) start:&error warning:&warning];
        } @catch (NSException *exception) {
            error = exception.reason ?: exception.name;
        }
        SXRecorderCopyString(warning, warningBuffer, warningCapacity);
        SXRecorderCopyString(error, errorBuffer, errorCapacity);
        return started;
    }
}

// Restarts screen capture at another position. Audio, camera and encoder keep running.
SX_EXPORT bool sx_recorder_set_region(void *handle, int32_t x, int32_t y, char *errorBuffer, int errorCapacity) {
    @autoreleasepool {
        SXRecorder *recorder = SXFromHandle(handle);
        NSString *error = nil;
        [recorder stopVideo];
        recorder->_config.x = x;
        recorder->_config.y = y;
        SCShareableContent *content = SXRecorderContent(&error);
        bool started = content != nil && [recorder startVideo:content error:&error];
        SXRecorderCopyString(error, errorBuffer, errorCapacity);
        return started;
    }
}

// Returns false when capture has failed.
SX_EXPORT bool sx_recorder_poll(void *handle, SXRecorderState *state, char *errorBuffer, int errorCapacity) {
    @autoreleasepool {
        SXRecorder *recorder = SXFromHandle(handle);
        state->hasFrame = recorder->_sources.count > 0;
        for (SXVideoSource *source in recorder->_sources) {
            CVPixelBufferRef frame = [source copyFrame];
            if (frame == NULL) state->hasFrame = 0;
            CVPixelBufferRelease(frame);
        }
        bool healthy;
        @synchronized (recorder) {
            state->ended = recorder->_ended;
            state->cameraFrames = recorder->_cameraFrames;
            state->cameraFailed = recorder->_cameraFailure != nil;
            SXRecorderCopyString(recorder->_failure, errorBuffer, errorCapacity);
            healthy = recorder->_failure == nil;
        }
        return healthy;
    }
}

SX_EXPORT void sx_recorder_camera_error(void *handle, char *buffer, int capacity) {
    @autoreleasepool {
        SXRecorder *recorder = SXFromHandle(handle);
        @synchronized (recorder) { SXRecorderCopyString(recorder->_cameraFailure, buffer, capacity); }
    }
}

SX_EXPORT void sx_recorder_disable_camera(void *handle) {
    @autoreleasepool { [SXFromHandle(handle) stopCamera]; }
}

// 1 when written, 0 when the encoder is busy, -1 on failure.
SX_EXPORT int sx_recorder_write_video(void *handle, int64_t frame, char *errorBuffer, int errorCapacity) {
    @autoreleasepool {
        NSString *error = nil;
        int result = -1;
        @try {
            result = [SXFromHandle(handle) writeVideo:frame error:&error];
        } @catch (NSException *exception) {
            error = exception.reason ?: exception.name;
        }
        SXRecorderCopyString(error, errorBuffer, errorCapacity);
        return result;
    }
}

// Copies the current picture as BGRA of the output size.
SX_EXPORT bool sx_recorder_copy_frame(void *handle, void *pixels, int rowBytes, char *errorBuffer, int errorCapacity) {
    @autoreleasepool {
        SXRecorder *recorder = SXFromHandle(handle);
        NSString *error = nil;
        CVPixelBufferRef frame = [recorder copyCurrentFrame:&error];
        if (frame != NULL && CVPixelBufferLockBaseAddress(frame, kCVPixelBufferLock_ReadOnly) == kCVReturnSuccess) {
            const uint8_t *source = CVPixelBufferGetBaseAddress(frame);
            size_t sourceStride = CVPixelBufferGetBytesPerRow(frame);
            size_t length = (size_t)recorder->_config.outputWidth * 4;
            for (int y = 0; y < recorder->_config.outputHeight; y++)
                memcpy((uint8_t *)pixels + (size_t)y * (size_t)rowBytes, source + (size_t)y * sourceStride, length);
            CVPixelBufferUnlockBaseAddress(frame, kCVPixelBufferLock_ReadOnly);
        } else if (error == nil) {
            error = @"The captured frame could not be read.";
        }
        CVPixelBufferRelease(frame);
        SXRecorderCopyString(error, errorBuffer, errorCapacity);
        return error == nil;
    }
}

SX_EXPORT bool sx_recorder_audio_ready(void *handle) {
    @autoreleasepool {
        SXRecorder *recorder = SXFromHandle(handle);
        // A failed writer is never ready; report it through the append instead of waiting for it.
        return recorder->_writer.status != AVAssetWriterStatusWriting || recorder->_audioInput.readyForMoreMediaData;
    }
}

// Interleaved 16-bit stereo at 48 kHz. firstFrame is its position on the recording timeline.
SX_EXPORT bool sx_recorder_write_audio(void *handle, const int16_t *samples, int32_t frames, int64_t firstFrame,
    char *errorBuffer, int errorCapacity) {
    @autoreleasepool {
        NSString *error = nil;
        BOOL written = NO;
        @try {
            written = [SXFromHandle(handle) writeAudio:samples frames:frames at:firstFrame error:&error];
        } @catch (NSException *exception) {
            error = exception.reason ?: exception.name;
        }
        SXRecorderCopyString(error, errorBuffer, errorCapacity);
        return written;
    }
}

SX_EXPORT void sx_recorder_end_video(void *handle) {
    @autoreleasepool { [SXFromHandle(handle) endVideo]; }
}

// No audio callback runs after this returns.
SX_EXPORT void sx_recorder_stop_capture(void *handle) {
    @autoreleasepool { [SXFromHandle(handle) stopCapture]; }
}

SX_EXPORT bool sx_recorder_finish(void *handle, int64_t durationTicks, char *errorBuffer, int errorCapacity) {
    @autoreleasepool {
        NSString *error = nil;
        BOOL finished = NO;
        @try {
            finished = [SXFromHandle(handle) finish:durationTicks error:&error];
        } @catch (NSException *exception) {
            error = exception.reason ?: exception.name;
        }
        SXRecorderCopyString(error, errorBuffer, errorCapacity);
        return finished;
    }
}

SX_EXPORT void sx_recorder_destroy(void *handle) {
    @autoreleasepool {
        SXRecorder *recorder = (__bridge_transfer SXRecorder *)handle;
        [recorder close];
    }
}
