// Dock badge used to show upload progress. MacOSNative.DockProgress.cs declares the managed side.

#import <AppKit/AppKit.h>

__attribute__((visibility("default"))) void sx_set_dock_badge(const char *label) {
    @autoreleasepool {
        // Copied before returning, because the managed string is only valid during the call.
        NSString *text = label != NULL ? @(label) : nil;
        dispatch_async(dispatch_get_main_queue(), ^{
            NSApp.dockTile.badgeLabel = text;
        });
    }
}
