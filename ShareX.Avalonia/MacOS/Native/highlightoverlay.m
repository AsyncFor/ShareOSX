// Click-through windows that show the mouse highlighter. MacOSNative.HighlightOverlay.cs declares the managed side.
// Coordinates are display points with a top-left origin. Main thread only.

#import <AppKit/AppKit.h>
#import <QuartzCore/QuartzCore.h>

#define SX_EXPORT __attribute__((visibility("default")))

// Covers one screen with a transparent window. It stays on screen while empty, so that a recording can include it from its start.
SX_EXPORT void *sx_highlight_overlay_create(double x, double y, double width, double height) {
    @autoreleasepool {
        // Cocoa's origin is the bottom-left corner of the primary display.
        NSRect frame = NSMakeRect(x, CGDisplayBounds(CGMainDisplayID()).size.height - y - height, width, height);
        NSWindow *window = [[NSWindow alloc] initWithContentRect:frame styleMask:NSWindowStyleMaskBorderless
                                                         backing:NSBackingStoreBuffered defer:NO];
        window.releasedWhenClosed = NO;
        // The screen recorder leaves ShareX windows out, except the one with this title.
        window.title = @"ShareX - Mouse highlighter overlay";
        window.opaque = NO;
        window.backgroundColor = NSColor.clearColor;
        window.hasShadow = NO;
        window.ignoresMouseEvents = YES;
        window.canHide = NO;
        window.excludedFromWindowsMenu = YES;
        window.animationBehavior = NSWindowAnimationBehaviorNone;
        window.level = CGShieldingWindowLevel();
        window.collectionBehavior = NSWindowCollectionBehaviorCanJoinAllSpaces | NSWindowCollectionBehaviorFullScreenAuxiliary |
            NSWindowCollectionBehaviorStationary | NSWindowCollectionBehaviorIgnoresCycle;

        NSView *view = [[NSView alloc] initWithFrame:NSMakeRect(0, 0, width, height)];
        view.layer = [CALayer layer];
        view.wantsLayer = YES;
        CALayer *effects = [CALayer layer];
        effects.hidden = YES;
        [view.layer addSublayer:effects];
        window.contentView = view;

        [window orderFrontRegardless];
        [CATransaction flush];
        return (__bridge_retained void *)window;
    }
}

// Shows premultiplied BGRA pixels at a position inside the window. The pixels are copied before this returns.
SX_EXPORT bool sx_highlight_overlay_show(void *handle, const void *pixels, int pixelWidth, int pixelHeight, int rowBytes,
    double x, double y, double width, double height) {
    @autoreleasepool {
        NSWindow *window = (__bridge NSWindow *)handle;
        CALayer *effects = window.contentView.layer.sublayers.firstObject;
        // The last row ends at its last pixel; the buffer can be wider than the image.
        CFDataRef data = CFDataCreate(NULL, pixels, (CFIndex)(pixelHeight - 1) * rowBytes + (CFIndex)pixelWidth * 4);
        if (data == NULL) return false;
        CGDataProviderRef provider = CGDataProviderCreateWithCFData(data);
        CGColorSpaceRef colorSpace = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        CGImageRef image = CGImageCreate((size_t)pixelWidth, (size_t)pixelHeight, 8, 32, (size_t)rowBytes, colorSpace,
            (CGBitmapInfo)kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little, provider, NULL, false, kCGRenderingIntentDefault);
        CGColorSpaceRelease(colorSpace);
        CGDataProviderRelease(provider);
        CFRelease(data);
        if (image == NULL) return false;

        // Like a topmost window, come in front of overlays that opened since the last highlight.
        if (effects.hidden) [window orderFrontRegardless];
        [CATransaction begin];
        [CATransaction setDisableActions:YES];
        effects.frame = CGRectMake(x, window.contentView.bounds.size.height - y - height, width, height);
        effects.contents = (__bridge id)image;
        effects.hidden = NO;
        [CATransaction commit];
        CGImageRelease(image);
        return true;
    }
}

SX_EXPORT void sx_highlight_overlay_hide(void *handle) {
    @autoreleasepool {
        CALayer *effects = ((__bridge NSWindow *)handle).contentView.layer.sublayers.firstObject;
        [CATransaction begin];
        [CATransaction setDisableActions:YES];
        effects.hidden = YES;
        effects.contents = nil;
        [CATransaction commit];
    }
}

SX_EXPORT void sx_highlight_overlay_destroy(void *handle) {
    @autoreleasepool {
        NSWindow *window = (__bridge_transfer NSWindow *)handle;
        [window orderOut:nil];
        [window close];
    }
}
