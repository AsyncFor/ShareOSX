#import <AppKit/AppKit.h>

#define SX_EXPORT __attribute__((visibility("default")))

// Lets mouse input pass through the window to whatever is below it. Main thread only.
SX_EXPORT void sx_set_click_through(void *nsWindow, bool clickThrough) {
    NSWindow *window = (__bridge NSWindow *)nsWindow;
    window.ignoresMouseEvents = clickThrough;
}

// Asks the window server to leave the window out of screenshots and recordings. ScreenCaptureKit on recent macOS may
// ignore sharingType, so the recorder also excludes ShareX windows itself. Main thread only.
SX_EXPORT void sx_exclude_from_capture(void *nsWindow, bool exclude) {
    NSWindow *window = (__bridge NSWindow *)nsWindow;
    window.sharingType = exclude ? NSWindowSharingNone : NSWindowSharingReadOnly;
}
