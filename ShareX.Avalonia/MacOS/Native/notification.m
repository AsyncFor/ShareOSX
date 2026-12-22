// Window behavior for toast notifications. MacOSNative.Notification.cs declares the managed side.

#import <AppKit/AppKit.h>

#define SX_EXPORT __attribute__((visibility("default")))

SX_EXPORT void sx_make_notification(void *handle) {
    NSWindow *window = (__bridge NSWindow *)handle;
    window.collectionBehavior = NSWindowCollectionBehaviorCanJoinAllSpaces | NSWindowCollectionBehaviorFullScreenAuxiliary |
        NSWindowCollectionBehaviorStationary | NSWindowCollectionBehaviorIgnoresCycle;
    window.level = NSStatusWindowLevel;
    window.hidesOnDeactivate = NO;
}
