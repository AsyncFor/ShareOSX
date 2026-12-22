#import <AppKit/AppKit.h>

// Draws a running application's icon into a square premultiplied BGRA buffer of size * size * 4 bytes.
__attribute__((visibility("default"))) bool sx_application_icon(int32_t processId, void *pixels, int size) {
    @autoreleasepool {
        NSImage *icon = [NSRunningApplication runningApplicationWithProcessIdentifier:processId].icon;
        if (icon == nil) return false;
        CGColorSpaceRef colorSpace = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        CGContextRef context = CGBitmapContextCreate(pixels, (size_t)size, (size_t)size, 8, (size_t)size * 4, colorSpace,
            (CGBitmapInfo)kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little);
        CGColorSpaceRelease(colorSpace);
        if (context == NULL) return false;
        CGContextClearRect(context, CGRectMake(0, 0, size, size));
        [NSGraphicsContext saveGraphicsState];
        NSGraphicsContext.currentContext = [NSGraphicsContext graphicsContextWithCGContext:context flipped:NO];
        [icon drawInRect:NSMakeRect(0, 0, size, size)];
        [NSGraphicsContext restoreGraphicsState];
        CGContextRelease(context);
        return true;
    }
}
