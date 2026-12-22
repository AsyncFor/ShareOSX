// Color emoji through Core Text, which shapes ZWJ sequences, flags and skin tones. MacOSNative.Emoji.cs declares the managed side.

#import <ApplicationServices/ApplicationServices.h>
#import <Foundation/Foundation.h>

#define SX_EXPORT __attribute__((visibility("default")))

// Draws one centered line into a premultiplied BGRA buffer that the caller cleared.
SX_EXPORT bool sx_emoji_render(const char *text, double fontSize, void *pixels, int width, int height, int rowBytes) {
    @autoreleasepool {
        NSString *string = text != NULL ? [NSString stringWithUTF8String:text] : nil;
        if (string.length == 0 || pixels == NULL) return false;

        CGColorSpaceRef colorSpace = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
        CGContextRef context = CGBitmapContextCreate(pixels, (size_t)width, (size_t)height, 8, (size_t)rowBytes, colorSpace,
            (CGBitmapInfo)kCGImageAlphaPremultipliedFirst | kCGBitmapByteOrder32Little);
        CGColorSpaceRelease(colorSpace);
        if (context == NULL) return false;

        CTFontRef font = CTFontCreateWithName(CFSTR("AppleColorEmoji"), fontSize, NULL);
        // Characters without a color glyph are drawn white, as on Windows.
        CGColorRef white = CGColorCreateSRGB(1, 1, 1, 1);
        NSAttributedString *attributed = [[NSAttributedString alloc] initWithString:string attributes:@{
            (__bridge NSString *)kCTFontAttributeName: (__bridge id)font,
            (__bridge NSString *)kCTForegroundColorAttributeName: (__bridge id)white
        }];
        CTLineRef line = CTLineCreateWithAttributedString((__bridge CFAttributedStringRef)attributed);

        CGFloat ascent = 0, descent = 0;
        double lineWidth = CTLineGetTypographicBounds(line, &ascent, &descent, NULL);
        bool drawn = lineWidth > 0 && ascent + descent > 0;
        if (drawn) {
            // A sequence the font cannot join comes out as several glyphs, which must not be cut off.
            double scale = MIN(1.0, MIN(width / lineWidth, height / (ascent + descent)));
            CGContextSetInterpolationQuality(context, kCGInterpolationHigh);
            CGContextTranslateCTM(context, (width - lineWidth * scale) / 2, (height - (ascent + descent) * scale) / 2 + descent * scale);
            CGContextScaleCTM(context, scale, scale);
            CGContextSetTextPosition(context, 0, 0);
            CTLineDraw(line, context);
        }

        CFRelease(line);
        CGColorRelease(white);
        CFRelease(font);
        CGContextRelease(context);
        return drawn;
    }
}
