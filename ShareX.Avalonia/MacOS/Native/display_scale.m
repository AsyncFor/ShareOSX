#import <ApplicationServices/ApplicationServices.h>

// Backing scale of the display at a point. Avalonia reports 1 for every screen, and sx_desktop_scale only the highest.
__attribute__((visibility("default"))) double sx_display_scale(double x, double y) {
    CGDirectDisplayID display = 0;
    uint32_t count = 0;
    if (CGGetDisplaysWithPoint(CGPointMake(x, y), 1, &display, &count) != kCGErrorSuccess || count == 0) return 1;
    CGDisplayModeRef mode = CGDisplayCopyDisplayMode(display);
    if (mode == NULL) return 1;
    size_t width = CGDisplayModeGetWidth(mode);
    double scale = width > 0 ? (double)CGDisplayModeGetPixelWidth(mode) / (double)width : 1;
    CGDisplayModeRelease(mode);
    return scale;
}
