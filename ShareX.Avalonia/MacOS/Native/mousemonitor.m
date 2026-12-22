// Mouse events of every application for the mouse highlighter. Watching them needs no permission.
// MacOSNative.MouseMonitor.cs declares the managed side.

#import <AppKit/AppKit.h>

#define SX_EXPORT __attribute__((visibility("default")))

// button: 0 left, 1 right, 2 middle, -1 plain move, -2 position only. Position is in global display points, top-left origin.
typedef void (*SXMouseCallback)(void *context, int32_t button, bool pressed, double x, double y);

// Returns a handle for sx_mouse_monitor_stop, or NULL. Main thread only; the callback runs there too.
SX_EXPORT void *sx_mouse_monitor_start(SXMouseCallback callback, void *context) {
    @autoreleasepool {
        NSEventMask mask = NSEventMaskMouseMoved | NSEventMaskLeftMouseDown | NSEventMaskLeftMouseUp | NSEventMaskLeftMouseDragged |
            NSEventMaskRightMouseDown | NSEventMaskRightMouseUp | NSEventMaskRightMouseDragged |
            NSEventMaskOtherMouseDown | NSEventMaskOtherMouseUp | NSEventMaskOtherMouseDragged;
        void (^report)(NSEvent *) = ^(NSEvent *event) {
            int32_t button = -2;
            bool pressed = false;
            // Left and right already follow the "primary button" setting of the system.
            switch (event.type) {
                case NSEventTypeMouseMoved: button = -1; break;
                case NSEventTypeLeftMouseDown: button = 0; pressed = true; break;
                case NSEventTypeLeftMouseUp: button = 0; break;
                case NSEventTypeRightMouseDown: button = 1; pressed = true; break;
                case NSEventTypeRightMouseUp: button = 1; break;
                case NSEventTypeOtherMouseDown: if (event.buttonNumber == 2) { button = 2; pressed = true; } break;
                case NSEventTypeOtherMouseUp: if (event.buttonNumber == 2) button = 2; break;
                default: break;
            }
            CGEventRef source = event.CGEvent;
            CGPoint position;
            if (source != NULL) {
                position = CGEventGetLocation(source);
            } else {
                NSPoint location = NSEvent.mouseLocation;
                position = CGPointMake(location.x, CGDisplayBounds(CGMainDisplayID()).size.height - location.y);
            }
            callback(context, button, pressed, position.x, position.y);
        };

        // Global monitors see other applications' events, local monitors see ShareX's own.
        id global = [NSEvent addGlobalMonitorForEventsMatchingMask:mask handler:report];
        id local = [NSEvent addLocalMonitorForEventsMatchingMask:mask handler:^NSEvent *(NSEvent *event) {
            report(event);
            return event;
        }];
        if (global == nil || local == nil) {
            if (global != nil) [NSEvent removeMonitor:global];
            if (local != nil) [NSEvent removeMonitor:local];
            return NULL;
        }
        // ShareX is in the background while it highlights; App Nap would delay the animation.
        id activity = [NSProcessInfo.processInfo beginActivityWithOptions:NSActivityUserInitiatedAllowingIdleSystemSleep
                                                                   reason:@"Highlighting the mouse"];
        return (__bridge_retained void *)@[global, local, activity];
    }
}

// Main thread only. The callback is not called after this returns.
SX_EXPORT void sx_mouse_monitor_stop(void *handle) {
    @autoreleasepool {
        NSArray *monitor = (__bridge_transfer NSArray *)handle;
        [NSEvent removeMonitor:monitor[0]];
        [NSEvent removeMonitor:monitor[1]];
        [NSProcessInfo.processInfo endActivity:monitor[2]];
    }
}
