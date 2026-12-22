// Login item of the main application bundle, through SMAppService.

#import <AppKit/AppKit.h>
#import <ServiceManagement/ServiceManagement.h>

#define SX_EXPORT __attribute__((visibility("default")))

// SMAppServiceStatus, or -1 for a bare executable, which cannot be a login item.
SX_EXPORT int sx_login_item_status(void) {
    @autoreleasepool {
        NSBundle *bundle = NSBundle.mainBundle;
        if (bundle.bundleIdentifier == nil || ![bundle.bundlePath.pathExtension isEqualToString:@"app"]) return -1;
        return (int)SMAppService.mainAppService.status;
    }
}

SX_EXPORT bool sx_set_login_item(bool enabled, char *error, int capacity) {
    @autoreleasepool {
        NSError *failure = nil;
        BOOL result = enabled ? [SMAppService.mainAppService registerAndReturnError:&failure]
                              : [SMAppService.mainAppService unregisterAndReturnError:&failure];
        if (!result && error != NULL && capacity > 0) {
            strlcpy(error, failure.localizedDescription.UTF8String ?: "", (size_t)capacity);
        }
        return result;
    }
}

SX_EXPORT void sx_open_login_item_settings(void) {
    @autoreleasepool {
        [SMAppService openSystemSettingsLoginItems];
    }
}
