#import <AppKit/AppKit.h>

#define SX_EXPORT __attribute__((visibility("default")))

// Keeps a pinned window above the menu bar and Dock on every Space, like a topmost window on Windows. Main thread only.
SX_EXPORT void sx_pin_window(void *handle, bool pinned) {
    NSWindow *window = (__bridge NSWindow *)handle;
    if (pinned) {
        window.collectionBehavior = NSWindowCollectionBehaviorCanJoinAllSpaces | NSWindowCollectionBehaviorFullScreenAuxiliary;
        window.level = NSStatusWindowLevel;
    } else {
        window.collectionBehavior = NSWindowCollectionBehaviorDefault;
        window.level = NSNormalWindowLevel;
    }
}
