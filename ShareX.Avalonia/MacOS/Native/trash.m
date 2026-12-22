#import <Foundation/Foundation.h>

__attribute__((visibility("default"))) bool sx_move_to_trash(const char *path) {
    @autoreleasepool {
        NSString *value = path == NULL ? nil : [NSString stringWithUTF8String:path];
        if (value == nil) return false;
        return [NSFileManager.defaultManager trashItemAtURL:[NSURL fileURLWithPath:value] resultingItemURL:nil error:nil];
    }
}
