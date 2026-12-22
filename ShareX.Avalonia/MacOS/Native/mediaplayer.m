// AVPlayer in an NSView for the video player and trimmer, and AVAssetImageGenerator for the trimmer's filmstrip.
// MacOSNative.MediaPlayer.cs declares the managed side.

#import <AppKit/AppKit.h>
#import <AVFoundation/AVFoundation.h>

#define SX_EXPORT __attribute__((visibility("default")))

// Matches MacOSPlayerEvent.
typedef NS_ENUM(int, SXPlayerEvent) {
    SXPlayerReady,
    SXPlayerFailed,
    SXPlayerPosition,
    SXPlayerPlaying,
    SXPlayerPaused,
    SXPlayerEnded,
    SXPlayerSeeked,
    SXPlayerClicked
};

typedef void (*SXPlayerCallback)(intptr_t context, int kind, double seconds, double width, double height, const char *message);

static void *SXItemContext = &SXItemContext;
static void *SXRateContext = &SXRateContext;

@interface SXPlayerView : NSView
@property (nonatomic, copy) void (^clicked)(void);
@end

@implementation SXPlayerView {
    BOOL _pressed;
}

// Keys stay with the Avalonia view.
- (BOOL)acceptsFirstResponder { return NO; }

- (BOOL)acceptsFirstMouse:(NSEvent *)event { return YES; }

- (void)mouseDown:(NSEvent *)event { _pressed = YES; }

- (void)mouseUp:(NSEvent *)event {
    BOOL inside = NSPointInRect([self convertPoint:event.locationInWindow fromView:nil], self.bounds);
    if (_pressed && inside && self.clicked != nil) self.clicked();
    _pressed = NO;
}

@end

@interface SXPlayer : NSObject
@property (nonatomic, readonly) AVPlayer *player;
@property (nonatomic, readonly) SXPlayerView *view;
@end

@implementation SXPlayer {
    SXPlayerCallback _callback;
    intptr_t _context;
    id _timeObserver;
    BOOL _reported;
}

- (instancetype)initWithCallback:(SXPlayerCallback)callback context:(intptr_t)context {
    if ((self = [super init]) == nil) return nil;
    _callback = callback;
    _context = context;
    _player = [[AVPlayer alloc] init];
    // Local files need no buffering, and waiting would delay the reaction to play and pause.
    _player.automaticallyWaitsToMinimizeStalling = NO;

    AVPlayerLayer *layer = [AVPlayerLayer playerLayerWithPlayer:_player];
    layer.videoGravity = AVLayerVideoGravityResizeAspect;
    layer.backgroundColor = CGColorGetConstantColor(kCGColorBlack);
    _view = [[SXPlayerView alloc] initWithFrame:NSZeroRect];
    _view.layer = layer;
    _view.wantsLayer = YES;

    __weak SXPlayer *weak = self;
    _view.clicked = ^{
        dispatch_async(dispatch_get_main_queue(), ^{ [weak emit:SXPlayerClicked seconds:0]; });
    };
    // Fires during playback and whenever the time jumps, which covers frame steps.
    _timeObserver = [_player addPeriodicTimeObserverForInterval:CMTimeMake(1, 30) queue:dispatch_get_main_queue()
                                                     usingBlock:^(CMTime time) {
        SXPlayer *strong = weak;
        if (strong.player.currentItem != nil) [strong emit:SXPlayerPosition seconds:CMTimeGetSeconds(time)];
    }];
    [_player addObserver:self forKeyPath:@"timeControlStatus" options:0 context:SXRateContext];
    return self;
}

- (void)emit:(SXPlayerEvent)kind seconds:(double)seconds {
    if (_callback != NULL) _callback(_context, kind, seconds, 0, 0, NULL);
}

- (void)fail:(NSError *)error {
    NSString *message = error.localizedDescription;
    if (error.localizedFailureReason != nil) message = [NSString stringWithFormat:@"%@ %@", message, error.localizedFailureReason];
    if (_callback != NULL) _callback(_context, SXPlayerFailed, 0, 0, 0, message.UTF8String);
}

// Reports once whether the item can be played: it needs a decodable video track, a size and a finite duration.
- (void)evaluate:(AVPlayerItem *)item {
    if (_reported) return;
    if (item.status == AVPlayerItemStatusFailed) {
        _reported = YES;
        [self fail:item.error];
        return;
    }
    if (item.status != AVPlayerItemStatusReadyToPlay || item.tracks.count == 0) return;

    BOOL video = NO;
    for (AVPlayerItemTrack *track in item.tracks) {
        AVAssetTrack *assetTrack = track.assetTrack;
        // Read by key: the file is already loaded, so this does not block.
        if ([assetTrack.mediaType isEqualToString:AVMediaTypeVideo] && [[assetTrack valueForKey:@"decodable"] boolValue]) video = YES;
    }
    CGSize size = item.presentationSize;
    // The size can arrive after the status; its observer calls again.
    if (video && (size.width <= 0 || size.height <= 0)) return;

    _reported = YES;
    double duration = CMTimeGetSeconds(item.duration);
    if (!video || !isfinite(duration) || duration <= 0) [self fail:nil];
    else if (_callback != NULL) _callback(_context, SXPlayerReady, duration, size.width, size.height, NULL);
}

// Observers and notifications arrive on any thread, and possibly while a player function runs.
- (void)observeValueForKeyPath:(NSString *)keyPath ofObject:(id)object change:(NSDictionary *)change context:(void *)context {
    if (context == SXItemContext) {
        dispatch_async(dispatch_get_main_queue(), ^{
            if (object == self.player.currentItem) [self evaluate:object];
        });
    } else if (context == SXRateContext) {
        dispatch_async(dispatch_get_main_queue(), ^{
            AVPlayerTimeControlStatus status = self.player.timeControlStatus;
            if (status == AVPlayerTimeControlStatusPlaying) [self emit:SXPlayerPlaying seconds:0];
            else if (status == AVPlayerTimeControlStatusPaused) [self emit:SXPlayerPaused seconds:0];
        });
    } else {
        [super observeValueForKeyPath:keyPath ofObject:object change:change context:context];
    }
}

- (void)itemEnded:(NSNotification *)notification {
    dispatch_async(dispatch_get_main_queue(), ^{
        if (notification.object == self.player.currentItem) [self emit:SXPlayerEnded seconds:0];
    });
}

- (void)itemFailed:(NSNotification *)notification {
    dispatch_async(dispatch_get_main_queue(), ^{
        if (notification.object == self.player.currentItem)
            [self fail:notification.userInfo[AVPlayerItemFailedToPlayToEndTimeErrorKey]];
    });
}

- (void)load:(NSURL *)url {
    [self unload];
    AVPlayerItem *item = [AVPlayerItem playerItemWithURL:url];
    for (NSString *key in @[@"status", @"tracks", @"presentationSize"])
        [item addObserver:self forKeyPath:key options:NSKeyValueObservingOptionInitial context:SXItemContext];
    NSNotificationCenter *center = NSNotificationCenter.defaultCenter;
    [center addObserver:self selector:@selector(itemEnded:) name:AVPlayerItemDidPlayToEndTimeNotification object:item];
    [center addObserver:self selector:@selector(itemFailed:) name:AVPlayerItemFailedToPlayToEndTimeNotification object:item];
    [_player replaceCurrentItemWithPlayerItem:item];
}

- (void)unload {
    AVPlayerItem *item = _player.currentItem;
    _reported = NO;
    if (item == nil) return;
    [_player pause];
    for (NSString *key in @[@"status", @"tracks", @"presentationSize"])
        [item removeObserver:self forKeyPath:key context:SXItemContext];
    [NSNotificationCenter.defaultCenter removeObserver:self name:nil object:item];
    [item cancelPendingSeeks];
    [_player replaceCurrentItemWithPlayerItem:nil];
}

- (void)seek:(double)seconds {
    AVPlayerItem *item = _player.currentItem;
    // Zero tolerance decodes to the requested frame instead of stopping at a keyframe.
    [_player seekToTime:CMTimeMakeWithSeconds(seconds, NSEC_PER_SEC) toleranceBefore:kCMTimeZero toleranceAfter:kCMTimeZero
      completionHandler:^(BOOL finished) {
        dispatch_async(dispatch_get_main_queue(), ^{
            if (item == self.player.currentItem) [self emit:SXPlayerSeeked seconds:CMTimeGetSeconds(self.player.currentTime)];
        });
    }];
}

- (void)invalidate {
    _callback = NULL;
    [self unload];
    [_player removeTimeObserver:_timeObserver];
    [_player removeObserver:self forKeyPath:@"timeControlStatus" context:SXRateContext];
    _view.clicked = nil;
}

@end

#pragma mark Player

// Main thread only.
SX_EXPORT void *sx_player_create(SXPlayerCallback callback, intptr_t context) {
    return (__bridge_retained void *)[[SXPlayer alloc] initWithCallback:callback context:context];
}

SX_EXPORT void sx_player_destroy(void *handle) {
    SXPlayer *player = (__bridge_transfer SXPlayer *)handle;
    [player invalidate];
}

SX_EXPORT void *sx_player_view(void *handle) { return (__bridge void *)((__bridge SXPlayer *)handle).view; }

SX_EXPORT void sx_player_load(void *handle, const char *path) {
    @autoreleasepool { [(__bridge SXPlayer *)handle load:[NSURL fileURLWithPath:@(path)]]; }
}

SX_EXPORT void sx_player_unload(void *handle) { [(__bridge SXPlayer *)handle unload]; }

SX_EXPORT void sx_player_play(void *handle) { [((__bridge SXPlayer *)handle).player play]; }

SX_EXPORT void sx_player_pause(void *handle) { [((__bridge SXPlayer *)handle).player pause]; }

SX_EXPORT void sx_player_seek(void *handle, double seconds) { [(__bridge SXPlayer *)handle seek:seconds]; }

SX_EXPORT void sx_player_step(void *handle, int frames) { [((__bridge SXPlayer *)handle).player.currentItem stepByCount:frames]; }

SX_EXPORT void sx_player_set_volume(void *handle, double volume) { ((__bridge SXPlayer *)handle).player.volume = (float)volume; }

SX_EXPORT void sx_player_set_muted(void *handle, bool muted) { ((__bridge SXPlayer *)handle).player.muted = muted; }

#pragma mark Thumbnails

SX_EXPORT void *sx_thumbnails_create(const char *path, int maximumWidth, int maximumHeight) {
    @autoreleasepool {
        AVURLAsset *asset = [AVURLAsset URLAssetWithURL:[NSURL fileURLWithPath:@(path)] options:nil];
        AVAssetImageGenerator *generator = [AVAssetImageGenerator assetImageGeneratorWithAsset:asset];
        generator.appliesPreferredTrackTransform = YES;
        generator.maximumSize = CGSizeMake(maximumWidth, maximumHeight);
        generator.requestedTimeToleranceBefore = kCMTimeZero;
        generator.requestedTimeToleranceAfter = kCMTimeZero;
        return (__bridge_retained void *)generator;
    }
}

// Blocks until the frame is decoded or cancelled. Writes opaque BGRA no larger than the maximum size.
SX_EXPORT bool sx_thumbnails_image(void *handle, double seconds, void *pixels, int *width, int *height) {
    @autoreleasepool {
        AVAssetImageGenerator *generator = (__bridge AVAssetImageGenerator *)handle;
        __block CGImageRef image = NULL;
        dispatch_semaphore_t done = dispatch_semaphore_create(0);
        [generator generateCGImageAsynchronouslyForTime:CMTimeMakeWithSeconds(seconds, NSEC_PER_SEC)
                                      completionHandler:^(CGImageRef result, CMTime actualTime, NSError *error) {
            if (result != NULL) image = CGImageRetain(result);
            dispatch_semaphore_signal(done);
        }];
        if (dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, 10 * NSEC_PER_SEC)) != 0 || image == NULL) return false;

        *width = MIN((int)CGImageGetWidth(image), (int)generator.maximumSize.width);
        *height = MIN((int)CGImageGetHeight(image), (int)generator.maximumSize.height);
        CGColorSpaceRef colorSpace = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        CGContextRef context = CGBitmapContextCreate(pixels, (size_t)*width, (size_t)*height, 8, (size_t)*width * 4, colorSpace,
            (CGBitmapInfo)kCGImageAlphaNoneSkipFirst | kCGBitmapByteOrder32Little);
        CGColorSpaceRelease(colorSpace);
        if (context != NULL) {
            CGContextDrawImage(context, CGRectMake(0, 0, *width, *height), image);
            CGContextRelease(context);
        }
        CGImageRelease(image);
        return context != NULL;
    }
}

SX_EXPORT void sx_thumbnails_cancel(void *handle) { [(__bridge AVAssetImageGenerator *)handle cancelAllCGImageGeneration]; }

SX_EXPORT void sx_thumbnails_destroy(void *handle) {
    AVAssetImageGenerator *generator = (__bridge_transfer AVAssetImageGenerator *)handle;
    [generator cancelAllCGImageGeneration];
}
