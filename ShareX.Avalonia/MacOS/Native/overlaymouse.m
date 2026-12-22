#import <AppKit/AppKit.h>

// A transparent window passes clicks on its see-through pixels to the windows below until this is set explicitly.
// Main thread only.
__attribute__((visibility("default"))) void sx_receive_mouse_events(void *window) {
    ((__bridge NSWindow *)window).ignoresMouseEvents = NO;
}
