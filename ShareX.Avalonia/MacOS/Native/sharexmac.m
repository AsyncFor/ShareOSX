// C ABI over the macOS frameworks that have no managed binding: ScreenCaptureKit, Carbon hotkeys, window list and AppKit.
// Coordinates are global display points with a top-left origin. MacOSNative.cs declares the managed side.

#import <AppKit/AppKit.h>
#import <ApplicationServices/ApplicationServices.h>
#import <AVFoundation/AVFoundation.h>
#import <Carbon/Carbon.h>
#import <PDFKit/PDFKit.h>
#import <QuickLookThumbnailing/QuickLookThumbnailing.h>
#import <ScreenCaptureKit/ScreenCaptureKit.h>
#import <Security/Security.h>

#define SX_EXPORT __attribute__((visibility("default")))

static const int64_t SXTimeoutSeconds = 10;

static void SXCopyString(NSString *value, char *buffer, int capacity) {
    if (buffer == NULL || capacity <= 0) return;
    buffer[0] = 0;
    if (value == nil) return;
    // getCString fails instead of truncating, and a cut UTF-8 sequence would be invalid, so drop whole characters.
    while (value.length > 0 && ![value getCString:buffer maxLength:(NSUInteger)capacity encoding:NSUTF8StringEncoding]) {
        buffer[0] = 0;
        NSRange last = [value rangeOfComposedCharacterSequenceAtIndex:value.length - 1];
        value = [value substringToIndex:last.location];
    }
}

static BOOL SXWait(dispatch_semaphore_t semaphore) {
    return dispatch_semaphore_wait(semaphore, dispatch_time(DISPATCH_TIME_NOW, SXTimeoutSeconds * NSEC_PER_SEC)) == 0;
}

#pragma mark Permissions

SX_EXPORT bool sx_has_capture_access(void) { return CGPreflightScreenCaptureAccess(); }

SX_EXPORT bool sx_request_capture_access(void) { return CGRequestScreenCaptureAccess(); }

SX_EXPORT bool sx_has_accessibility_access(bool prompt) {
    return AXIsProcessTrustedWithOptions((__bridge CFDictionaryRef) @{(__bridge NSString *)kAXTrustedCheckOptionPrompt: @(prompt)});
}

#pragma mark Displays and cursor

// Highest backing scale of the active displays. CoreGraphics is used because NSScreen is limited to the main thread.
SX_EXPORT double sx_desktop_scale(void) {
    CGDirectDisplayID displays[32];
    uint32_t count = 0;
    double scale = 1;
    if (CGGetActiveDisplayList(32, displays, &count) != kCGErrorSuccess) return scale;
    for (uint32_t i = 0; i < count; i++) {
        CGDisplayModeRef mode = CGDisplayCopyDisplayMode(displays[i]);
        if (mode == NULL) continue;
        size_t width = CGDisplayModeGetWidth(mode);
        if (width > 0) scale = MAX(scale, (double)CGDisplayModeGetPixelWidth(mode) / (double)width);
        CGDisplayModeRelease(mode);
    }
    return scale;
}

SX_EXPORT void sx_cursor_position(double *x, double *y) {
    CGEventRef event = CGEventCreate(NULL);
    CGPoint point = event != NULL ? CGEventGetLocation(event) : CGPointZero;
    if (event != NULL) CFRelease(event);
    *x = point.x;
    *y = point.y;
}

SX_EXPORT void sx_set_cursor_position(double x, double y) {
    CGWarpMouseCursorPosition(CGPointMake(x, y));
    // Warping otherwise freezes mouse movement for a quarter of a second.
    CGAssociateMouseAndMouseCursorPosition(true);
}

#pragma mark Windows

typedef struct {
    uint32_t windowId;
    int32_t processId;
    int32_t layer;
    int32_t onScreen;
    double x, y, width, height, alpha;
} SXWindow;

static bool SXReadWindow(NSDictionary *info, SXWindow *window) {
    CGRect bounds;
    if (!CGRectMakeWithDictionaryRepresentation((__bridge CFDictionaryRef)info[(__bridge NSString *)kCGWindowBounds], &bounds)) return false;
    window->windowId = [info[(__bridge NSString *)kCGWindowNumber] unsignedIntValue];
    window->processId = [info[(__bridge NSString *)kCGWindowOwnerPID] intValue];
    window->layer = [info[(__bridge NSString *)kCGWindowLayer] intValue];
    window->onScreen = [info[(__bridge NSString *)kCGWindowIsOnscreen] boolValue];
    window->alpha = [info[(__bridge NSString *)kCGWindowAlpha] doubleValue];
    window->x = bounds.origin.x;
    window->y = bounds.origin.y;
    window->width = bounds.size.width;
    window->height = bounds.size.height;
    return true;
}

static NSDictionary *SXWindowInfo(uint32_t windowId) {
    NSArray *list = CFBridgingRelease(CGWindowListCopyWindowInfo(kCGWindowListOptionIncludingWindow, windowId));
    return list.firstObject;
}

// Visible windows, front to back. Returns the number written.
SX_EXPORT int sx_windows(SXWindow *windows, int capacity) {
    @autoreleasepool {
        NSArray *list = CFBridgingRelease(CGWindowListCopyWindowInfo(
            kCGWindowListOptionOnScreenOnly | kCGWindowListExcludeDesktopElements, kCGNullWindowID));
        int count = 0;
        for (NSDictionary *info in list) {
            if (count == capacity) break;
            if (SXReadWindow(info, &windows[count])) count++;
        }
        return count;
    }
}

SX_EXPORT bool sx_window(uint32_t windowId, SXWindow *window) {
    @autoreleasepool {
        NSDictionary *info = SXWindowInfo(windowId);
        return info != nil && SXReadWindow(info, window);
    }
}

// The title is empty without Screen Recording permission.
SX_EXPORT void sx_window_title(uint32_t windowId, char *buffer, int capacity) {
    @autoreleasepool { SXCopyString(SXWindowInfo(windowId)[(__bridge NSString *)kCGWindowName], buffer, capacity); }
}

SX_EXPORT void sx_window_owner(uint32_t windowId, char *buffer, int capacity) {
    @autoreleasepool { SXCopyString(SXWindowInfo(windowId)[(__bridge NSString *)kCGWindowOwnerName], buffer, capacity); }
}

// The frontmost normal window of the active application, or 0.
SX_EXPORT uint32_t sx_foreground_window(void) {
    @autoreleasepool {
        pid_t pid = NSWorkspace.sharedWorkspace.frontmostApplication.processIdentifier;
        NSArray *list = CFBridgingRelease(CGWindowListCopyWindowInfo(
            kCGWindowListOptionOnScreenOnly | kCGWindowListExcludeDesktopElements, kCGNullWindowID));
        for (NSDictionary *info in list) {
            SXWindow window;
            if (SXReadWindow(info, &window) && window.processId == pid && window.layer == 0 && window.alpha > 0) return window.windowId;
        }
        return 0;
    }
}

// Activates the owning application. With Accessibility permission the window itself is raised too.
SX_EXPORT bool sx_activate_window(uint32_t windowId) {
    @autoreleasepool {
        SXWindow target;
        NSDictionary *info = SXWindowInfo(windowId);
        if (info == nil || !SXReadWindow(info, &target)) return false;
        if (AXIsProcessTrusted()) {
            AXUIElementRef application = AXUIElementCreateApplication(target.processId);
            CFTypeRef value = NULL;
            if (AXUIElementCopyAttributeValue(application, kAXWindowsAttribute, &value) == kAXErrorSuccess) {
                for (id element in (__bridge NSArray *)value) {
                    AXUIElementRef window = (__bridge AXUIElementRef)element;
                    CFTypeRef positionValue = NULL, sizeValue = NULL;
                    CGPoint position = CGPointZero;
                    CGSize size = CGSizeZero;
                    if (AXUIElementCopyAttributeValue(window, kAXPositionAttribute, &positionValue) == kAXErrorSuccess)
                        AXValueGetValue(positionValue, kAXValueTypeCGPoint, &position);
                    if (AXUIElementCopyAttributeValue(window, kAXSizeAttribute, &sizeValue) == kAXErrorSuccess)
                        AXValueGetValue(sizeValue, kAXValueTypeCGSize, &size);
                    if (positionValue != NULL) CFRelease(positionValue);
                    if (sizeValue != NULL) CFRelease(sizeValue);
                    // Accessibility elements carry no window number, so match them by frame.
                    if (fabs(position.x - target.x) < 1 && fabs(position.y - target.y) < 1 &&
                        fabs(size.width - target.width) < 1 && fabs(size.height - target.height) < 1) {
                        AXUIElementPerformAction(window, kAXRaiseAction);
                        break;
                    }
                }
                CFRelease(value);
            }
            CFRelease(application);
        }
        return [[NSRunningApplication runningApplicationWithProcessIdentifier:target.processId] activateWithOptions:0];
    }
}

SX_EXPORT uint32_t sx_window_number(void *window) { return (uint32_t)((__bridge NSWindow *)window).windowNumber; }

// Places a borderless window over everything, including the menu bar and full screen spaces. Main thread only.
SX_EXPORT void sx_make_overlay(void *handle, double x, double y, double width, double height) {
    NSWindow *window = (__bridge NSWindow *)handle;
    window.collectionBehavior = NSWindowCollectionBehaviorCanJoinAllSpaces | NSWindowCollectionBehaviorFullScreenAuxiliary |
        NSWindowCollectionBehaviorStationary | NSWindowCollectionBehaviorIgnoresCycle;
    window.level = CGShieldingWindowLevel();
    window.hasShadow = NO;
    window.animationBehavior = NSWindowAnimationBehaviorNone;
    // Cocoa's origin is the bottom-left corner of the primary display.
    CGFloat primaryHeight = CGDisplayBounds(CGMainDisplayID()).size.height;
    [window setFrame:NSMakeRect(x, primaryHeight - y - height, width, height) display:YES];
}

#pragma mark Screenshots

static CGImageRef SXCaptureImage(SCContentFilter *filter, SCStreamConfiguration *configuration, NSString **error) CF_RETURNS_RETAINED {
    __block CGImageRef result = NULL;
    __block NSString *failure = nil;
    dispatch_semaphore_t done = dispatch_semaphore_create(0);
    [SCScreenshotManager captureImageWithFilter:filter configuration:configuration completionHandler:^(CGImageRef image, NSError *captureError) {
        if (image != NULL) result = CGImageRetain(image);
        failure = captureError.localizedDescription;
        dispatch_semaphore_signal(done);
    }];
    if (!SXWait(done)) {
        *error = @"Screen capture timed out.";
        return NULL;
    }
    if (result == NULL) *error = failure ?: @"Screen capture returned no image.";
    return result;
}

static SCShareableContent *SXShareableContent(NSString **error) {
    __block SCShareableContent *result = nil;
    __block NSString *failure = nil;
    dispatch_semaphore_t done = dispatch_semaphore_create(0);
    [SCShareableContent getShareableContentExcludingDesktopWindows:NO onScreenWindowsOnly:YES
                                                 completionHandler:^(SCShareableContent *content, NSError *contentError) {
        result = content;
        failure = contentError.localizedDescription;
        dispatch_semaphore_signal(done);
    }];
    if (!SXWait(done)) {
        *error = @"Listing screen content timed out.";
        return nil;
    }
    if (result == nil) *error = failure ?: @"Screen content is unavailable.";
    return result;
}

static CGContextRef SXCreateContext(void *pixels, int width, int height, int rowBytes) CF_RETURNS_RETAINED {
    CGColorSpaceRef colorSpace = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    CGContextRef context = CGBitmapContextCreate(pixels, (size_t)width, (size_t)height, 8, (size_t)rowBytes, colorSpace,
        (CGBitmapInfo)kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little);
    CGColorSpaceRelease(colorSpace);
    return context;
}

static SCStreamConfiguration *SXConfiguration(size_t width, size_t height, bool cursor) {
    SCStreamConfiguration *configuration = [SCStreamConfiguration new];
    configuration.width = width;
    configuration.height = height;
    configuration.showsCursor = cursor;
    configuration.pixelFormat = kCVPixelFormatType_32BGRA;
    configuration.colorSpaceName = kCGColorSpaceSRGB;
    configuration.captureResolution = SCCaptureResolutionBest;
    return configuration;
}

// Captures a desktop area into an opaque BGRA buffer of pixelWidth x pixelHeight. Areas outside every display are black.
SX_EXPORT bool sx_capture_rect(double x, double y, double width, double height, bool cursor,
    void *pixels, int pixelWidth, int pixelHeight, int rowBytes, char *errorBuffer, int errorCapacity) {
    @autoreleasepool {
        NSString *error = nil;
        SCShareableContent *content = SXShareableContent(&error);
        CGContextRef context = content != nil ? SXCreateContext(pixels, pixelWidth, pixelHeight, rowBytes) : NULL;
        if (content != nil && context == NULL) error = @"Unable to create the capture surface.";
        if (context != NULL) {
            CGContextSetRGBFillColor(context, 0, 0, 0, 1);
            CGContextFillRect(context, CGRectMake(0, 0, pixelWidth, pixelHeight));
        }
        double scaleX = pixelWidth / width, scaleY = pixelHeight / height;
        for (SCDisplay *display in context != NULL ? content.displays : @[]) {
            CGRect area = CGRectIntersection(display.frame, CGRectMake(x, y, width, height));
            if (CGRectIsEmpty(area)) continue;
            SCStreamConfiguration *configuration = SXConfiguration(
                (size_t)MAX(1, llround(area.size.width * scaleX)), (size_t)MAX(1, llround(area.size.height * scaleY)), cursor);
            configuration.sourceRect = CGRectOffset(area, -display.frame.origin.x, -display.frame.origin.y);
            SCContentFilter *filter = [[SCContentFilter alloc] initWithDisplay:display excludingWindows:@[]];
            CGImageRef image = SXCaptureImage(filter, configuration, &error);
            if (image == NULL) break;
            CGContextDrawImage(context, CGRectMake((area.origin.x - x) * scaleX,
                pixelHeight - (area.origin.y - y + area.size.height) * scaleY, area.size.width * scaleX, area.size.height * scaleY), image);
            CGImageRelease(image);
        }
        if (context != NULL) CGContextRelease(context);
        SXCopyString(error, errorBuffer, errorCapacity);
        return error == nil;
    }
}

// Captures one window without anything covering it. The buffer should match the window size times the desktop scale.
SX_EXPORT bool sx_capture_window(uint32_t windowId, bool cursor, bool shadow,
    void *pixels, int pixelWidth, int pixelHeight, int rowBytes, char *errorBuffer, int errorCapacity) {
    @autoreleasepool {
        NSString *error = nil;
        SCShareableContent *content = SXShareableContent(&error);
        SCWindow *target = nil;
        for (SCWindow *window in content.windows) {
            if (window.windowID == windowId) {
                target = window;
                break;
            }
        }
        if (content != nil && target == nil) error = @"The window is no longer available.";
        if (target != nil) {
            SCStreamConfiguration *configuration = SXConfiguration((size_t)pixelWidth, (size_t)pixelHeight, cursor);
            configuration.ignoreShadowsSingleWindow = !shadow;
            configuration.backgroundColor = CGColorGetConstantColor(kCGColorClear);
            CGImageRef image = SXCaptureImage([[SCContentFilter alloc] initWithDesktopIndependentWindow:target], configuration, &error);
            CGContextRef context = image != NULL ? SXCreateContext(pixels, pixelWidth, pixelHeight, rowBytes) : NULL;
            if (image != NULL && context == NULL) error = @"Unable to create the capture surface.";
            if (context != NULL) {
                CGContextDrawImage(context, CGRectMake(0, 0, pixelWidth, pixelHeight), image);
                CGContextRelease(context);
            }
            if (image != NULL) CGImageRelease(image);
        }
        SXCopyString(error, errorBuffer, errorCapacity);
        return error == nil;
    }
}

#pragma mark Global hotkeys

typedef void (*SXHotkeyCallback)(uint32_t identifier);

static const OSType SXHotkeySignature = 'ShrX';
static SXHotkeyCallback SXHotkeyHandler;
static EventHandlerRef SXHotkeyEventHandler;

static OSStatus SXOnHotkey(EventHandlerCallRef next, EventRef event, void *context) {
    EventHotKeyID identifier;
    OSStatus status = GetEventParameter(event, kEventParamDirectObject, typeEventHotKeyID, NULL, sizeof(identifier), NULL, &identifier);
    if (status != noErr || identifier.signature != SXHotkeySignature || SXHotkeyHandler == NULL) return eventNotHandledErr;
    SXHotkeyHandler(identifier.id);
    return noErr;
}

// Main thread only, like the two functions below. Hotkeys need no permission.
SX_EXPORT bool sx_hotkeys_start(SXHotkeyCallback callback) {
    SXHotkeyHandler = callback;
    if (SXHotkeyEventHandler != NULL) return true;
    EventTypeSpec type = {kEventClassKeyboard, kEventHotKeyPressed};
    return InstallEventHandler(GetApplicationEventTarget(), SXOnHotkey, 1, &type, NULL, &SXHotkeyEventHandler) == noErr;
}

// Returns a handle for sx_hotkey_unregister, or NULL when the combination is taken or unsupported.
SX_EXPORT void *sx_hotkey_register(uint32_t identifier, uint32_t keyCode, uint32_t modifiers) {
    EventHotKeyRef hotkey = NULL;
    EventHotKeyID hotkeyId = {SXHotkeySignature, identifier};
    return RegisterEventHotKey(keyCode, modifiers, hotkeyId, GetApplicationEventTarget(), 0, &hotkey) == noErr ? hotkey : NULL;
}

SX_EXPORT bool sx_hotkey_unregister(void *hotkey) { return UnregisterEventHotKey((EventHotKeyRef)hotkey) == noErr; }

#pragma mark Cursor image

// Writes the current system cursor at the given scale as premultiplied BGRA. Returns false when it is hidden or does not fit.
SX_EXPORT bool sx_cursor_image(double scale, void *pixels, int capacity, int *width, int *height, double *hotspotX, double *hotspotY) {
    @autoreleasepool {
        NSCursor *cursor = NSCursor.currentSystemCursor;
        if (cursor == nil) return false;
        NSSize size = cursor.image.size;
        *width = (int)ceil(size.width * scale);
        *height = (int)ceil(size.height * scale);
        *hotspotX = cursor.hotSpot.x * scale;
        *hotspotY = cursor.hotSpot.y * scale;
        if (*width <= 0 || *height <= 0 || (int64_t)*width * *height * 4 > capacity) return false;
        memset(pixels, 0, (size_t)*width * (size_t)*height * 4);
        CGContextRef context = SXCreateContext(pixels, *width, *height, *width * 4);
        if (context == NULL) return false;
        [NSGraphicsContext saveGraphicsState];
        NSGraphicsContext.currentContext = [NSGraphicsContext graphicsContextWithCGContext:context flipped:NO];
        [cursor.image drawInRect:NSMakeRect(0, 0, *width, *height)];
        [NSGraphicsContext restoreGraphicsState];
        CGContextRelease(context);
        return true;
    }
}

#pragma mark Input

// Sending input needs Accessibility permission; macOS silently drops the events without it.
SX_EXPORT void sx_send_mouse_move(double x, double y) {
    CGEventRef event = CGEventCreateMouseEvent(NULL, kCGEventMouseMoved, CGPointMake(x, y), kCGMouseButtonLeft);
    CGEventPost(kCGHIDEventTap, event);
    CFRelease(event);
}

// button: 0 left, 1 right, 2 middle, 3 and 4 extra buttons.
SX_EXPORT void sx_send_mouse_button(int button, bool up) {
    CGEventRef current = CGEventCreate(NULL);
    CGPoint position = CGEventGetLocation(current);
    CFRelease(current);
    CGEventType type = button == 0 ? (up ? kCGEventLeftMouseUp : kCGEventLeftMouseDown) :
        button == 1 ? (up ? kCGEventRightMouseUp : kCGEventRightMouseDown) : (up ? kCGEventOtherMouseUp : kCGEventOtherMouseDown);
    CGEventRef event = CGEventCreateMouseEvent(NULL, type, position, (CGMouseButton)button);
    CGEventPost(kCGHIDEventTap, event);
    CFRelease(event);
}

SX_EXPORT void sx_send_mouse_wheel(int lines) {
    CGEventRef event = CGEventCreateScrollWheelEvent(NULL, kCGScrollEventUnitLine, 1, lines);
    CGEventPost(kCGHIDEventTap, event);
    CFRelease(event);
}

SX_EXPORT void sx_send_key(uint16_t keyCode, bool up) {
    CGEventRef event = CGEventCreateKeyboardEvent(NULL, keyCode, !up);
    CGEventPost(kCGHIDEventTap, event);
    CFRelease(event);
}

SX_EXPORT void sx_send_character(uint16_t character, bool up) {
    CGEventRef event = CGEventCreateKeyboardEvent(NULL, 0, !up);
    CGEventKeyboardSetUnicodeString(event, 1, &character);
    CGEventPost(kCGHIDEventTap, event);
    CFRelease(event);
}

#pragma mark Keychain

// Returns the random key that protects saved credentials, creating it on first use.
SX_EXPORT bool sx_settings_key(void *key, int length) {
    @autoreleasepool {
        NSDictionary *item = @{
            (__bridge id)kSecClass: (__bridge id)kSecClassGenericPassword,
            (__bridge id)kSecAttrService: @"ShareX",
            (__bridge id)kSecAttrAccount: @"Settings encryption key"
        };
        NSMutableDictionary *query = [item mutableCopy];
        query[(__bridge id)kSecReturnData] = @YES;
        CFTypeRef found = NULL;
        OSStatus status = SecItemCopyMatching((__bridge CFDictionaryRef)query, &found);
        if (status == errSecSuccess) {
            NSData *data = CFBridgingRelease(found);
            if (data.length != (NSUInteger)length) return false;
            [data getBytes:key length:(NSUInteger)length];
            return true;
        }
        // Any other error, such as a denied prompt, must not replace a key that existing settings depend on.
        if (status != errSecItemNotFound || SecRandomCopyBytes(kSecRandomDefault, (size_t)length, key) != errSecSuccess) return false;
        NSMutableDictionary *added = [item mutableCopy];
        added[(__bridge id)kSecValueData] = [NSData dataWithBytes:key length:(NSUInteger)length];
        return SecItemAdd((__bridge CFDictionaryRef)added, NULL) == errSecSuccess;
    }
}

#pragma mark Sound, printing and thumbnails

// Plays an audio file held in memory and returns when it has finished.
SX_EXPORT bool sx_play_sound(const void *data, int length) {
    @autoreleasepool {
        AVAudioPlayer *player = [[AVAudioPlayer alloc] initWithData:[NSData dataWithBytes:data length:(NSUInteger)length] error:nil];
        if (player == nil || ![player play]) return false;
        [NSThread sleepForTimeInterval:player.duration];
        return true;
    }
}

// Paper size of the default printer in points.
SX_EXPORT void sx_paper_size(double *width, double *height) {
    NSSize size = NSPrintInfo.sharedPrintInfo.paperSize;
    *width = size.width;
    *height = size.height;
}

// Main thread only. Returns false when the user cancels.
SX_EXPORT bool sx_print_pdf(const void *data, int length, const char *title, const char *printerName, bool showDialog) {
    @autoreleasepool {
        PDFDocument *document = [[PDFDocument alloc] initWithData:[NSData dataWithBytes:data length:(NSUInteger)length]];
        if (document == nil) return false;
        NSPrintInfo *info = [NSPrintInfo.sharedPrintInfo copy];
        info.topMargin = info.bottomMargin = info.leftMargin = info.rightMargin = 0;
        NSPrinter *printer = printerName != NULL ? [NSPrinter printerWithName:@(printerName)] : nil;
        if (printer != nil) info.printer = printer;
        NSPrintOperation *operation = [document printOperationForPrintInfo:info scalingMode:kPDFPrintPageScaleNone autoRotate:NO];
        operation.jobTitle = @(title);
        operation.showsPrintPanel = showDialog;
        return [operation runOperation];
    }
}

// Quick Look thumbnail as premultiplied BGRA. The size is the maximum on input and the actual size on output.
SX_EXPORT bool sx_file_thumbnail(const char *path, void *pixels, int *width, int *height) {
    @autoreleasepool {
        QLThumbnailGenerationRequest *request = [[QLThumbnailGenerationRequest alloc]
            initWithFileAtURL:[NSURL fileURLWithPath:@(path)] size:CGSizeMake(*width, *height) scale:1
            representationTypes:QLThumbnailGenerationRequestRepresentationTypeThumbnail];
        __block CGImageRef image = NULL;
        dispatch_semaphore_t done = dispatch_semaphore_create(0);
        [QLThumbnailGenerator.sharedGenerator generateBestRepresentationForRequest:request
                                                                 completionHandler:^(QLThumbnailRepresentation *thumbnail, NSError *error) {
            if (thumbnail != nil) image = CGImageRetain(thumbnail.CGImage);
            dispatch_semaphore_signal(done);
        }];
        if (!SXWait(done) || image == NULL) return false;
        int imageWidth = MIN(*width, (int)CGImageGetWidth(image)), imageHeight = MIN(*height, (int)CGImageGetHeight(image));
        CGContextRef context = SXCreateContext(pixels, imageWidth, imageHeight, imageWidth * 4);
        if (context != NULL) {
            CGContextClearRect(context, CGRectMake(0, 0, imageWidth, imageHeight));
            CGContextDrawImage(context, CGRectMake(0, 0, imageWidth, imageHeight), image);
            CGContextRelease(context);
            *width = imageWidth;
            *height = imageHeight;
        }
        CGImageRelease(image);
        return context != NULL;
    }
}
