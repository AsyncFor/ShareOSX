// Image files through ImageIO, for what Skia cannot do, above all TIFF. MacOSNative.ImageIO.cs declares the managed side.

#import <Foundation/Foundation.h>
#import <ImageIO/ImageIO.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>

#define SX_EXPORT __attribute__((visibility("default")))

// Opens the first page of an image file, upright. Returns a CGImage for sx_imageio_close, or NULL when it cannot be read.
// The resolution is 0 when the file has none.
SX_EXPORT void *sx_imageio_open(const char *path, int *width, int *height, double *dpi) {
    @autoreleasepool {
        *width = *height = 0;
        *dpi = 0;
        NSURL *url = [NSURL fileURLWithFileSystemRepresentation:path isDirectory:NO relativeToURL:nil];
        CGImageSourceRef source = CGImageSourceCreateWithURL((__bridge CFURLRef)url, NULL);
        if (source == NULL) return NULL;

        CGImageRef image = NULL;
        NSDictionary *properties = CFBridgingRelease(CGImageSourceCopyPropertiesAtIndex(source, 0, NULL));
        if ([properties[(__bridge NSString *)kCGImagePropertyOrientation] intValue] > 1) {
            // A full size thumbnail is how ImageIO applies the orientation tag.
            int size = MAX([properties[(__bridge NSString *)kCGImagePropertyPixelWidth] intValue],
                [properties[(__bridge NSString *)kCGImagePropertyPixelHeight] intValue]);
            image = CGImageSourceCreateThumbnailAtIndex(source, 0, (__bridge CFDictionaryRef) @{
                (__bridge NSString *)kCGImageSourceCreateThumbnailFromImageAlways: @YES,
                (__bridge NSString *)kCGImageSourceCreateThumbnailWithTransform: @YES,
                (__bridge NSString *)kCGImageSourceThumbnailMaxPixelSize: @(size)
            });
        } else {
            image = CGImageSourceCreateImageAtIndex(source, 0, NULL);
        }
        CFRelease(source);
        if (image == NULL) return NULL;

        *width = (int)CGImageGetWidth(image);
        *height = (int)CGImageGetHeight(image);
        *dpi = [properties[(__bridge NSString *)kCGImagePropertyDPIWidth] doubleValue];
        return (void *)image;
    }
}

// Draws an opened image into a cleared premultiplied BGRA buffer of the same size.
SX_EXPORT bool sx_imageio_draw(void *image, void *pixels, int rowBytes) {
    if (pixels == NULL) return false;
    size_t width = CGImageGetWidth((CGImageRef)image), height = CGImageGetHeight((CGImageRef)image);
    CGColorSpaceRef colorSpace = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    CGContextRef context = CGBitmapContextCreate(pixels, width, height, 8, (size_t)rowBytes, colorSpace,
        (CGBitmapInfo)kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little);
    CGColorSpaceRelease(colorSpace);
    if (context == NULL) return false;
    CGContextDrawImage(context, CGRectMake(0, 0, width, height), (CGImageRef)image);
    CGContextRelease(context);
    return true;
}

SX_EXPORT void sx_imageio_close(void *image) { CGImageRelease((CGImageRef)image); }

// Encodes BGRA pixels as a single page LZW TIFF. Returns the data for sx_imageio_release, or NULL.
SX_EXPORT void *sx_imageio_tiff(const void *pixels, int width, int height, int rowBytes, bool premultiplied, double dpi,
    const void **bytes, long *length) {
    @autoreleasepool {
        CGColorSpaceRef colorSpace = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        CGDataProviderRef provider = CGDataProviderCreateWithData(NULL, pixels, (size_t)rowBytes * (size_t)height, NULL);
        CGImageRef image = CGImageCreate((size_t)width, (size_t)height, 8, 32, (size_t)rowBytes, colorSpace,
            (CGBitmapInfo)(premultiplied ? kCGImageAlphaPremultipliedFirst : kCGImageAlphaFirst) | kCGBitmapByteOrder32Little,
            provider, NULL, false, kCGRenderingIntentDefault);
        CGDataProviderRelease(provider);
        CGColorSpaceRelease(colorSpace);
        if (image == NULL) return NULL;

        NSMutableData *data = [NSMutableData data];
        CGImageDestinationRef destination = CGImageDestinationCreateWithData((__bridge CFMutableDataRef)data,
            (__bridge CFStringRef)UTTypeTIFF.identifier, 1, NULL);
        bool encoded = false;
        if (destination != NULL) {
            CGImageDestinationAddImage(destination, image, (__bridge CFDictionaryRef) @{
                (__bridge NSString *)kCGImagePropertyDPIWidth: @(dpi),
                (__bridge NSString *)kCGImagePropertyDPIHeight: @(dpi),
                // 5 is LZW: lossless and readable everywhere.
                (__bridge NSString *)kCGImagePropertyTIFFDictionary: @{(__bridge NSString *)kCGImagePropertyTIFFCompression: @5}
            });
            encoded = CGImageDestinationFinalize(destination);
            CFRelease(destination);
        }
        CGImageRelease(image);
        if (!encoded) return NULL;

        *bytes = data.bytes;
        *length = (long)data.length;
        return (void *)CFBridgingRetain(data);
    }
}

SX_EXPORT void sx_imageio_release(void *data) { CFRelease(data); }
