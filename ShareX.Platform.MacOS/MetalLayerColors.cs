#region License Information (GPL v3)

/*
    ShareX - A program that allows you to take screenshots and share any file type
    Copyright (c) 2007-2026 ShareX Team

    This program is free software; you can redistribute it and/or
    modify it under the terms of the GNU General Public License
    as published by the Free Software Foundation; either version 2
    of the License, or (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program; if not, write to the Free Software
    Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA  02110-1301, USA.

    Optionally you can also view the license at <http://www.gnu.org/licenses/>.
*/

#endregion License Information (GPL v3)

using ShareX.Platform.MacOS.Native;
using System;
using System.Runtime.InteropServices;

namespace ShareX.Platform.MacOS;

/// <summary>
/// Avalonia draws its windows and popups into CAMetalLayers without a color space. macOS sends the pixels of such a layer to the
/// display unconverted, whatever the window's own colorSpace is, so sRGB colors look too vivid on a wide gamut display.
/// </summary>
/// <remarks>
/// Avalonia creates the layer while it renders a window's first frame and has no event for it. Extending setDevice:, which every
/// new layer goes through, sets the color space before anything is drawn.
/// </remarks>
internal static unsafe class MetalLayerColors
{
    private static readonly object sync = new object();
    private static delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> setDevice;

    public static void UseSrgb()
    {
        lock (sync)
        {
            if (setDevice != null)
            {
                return;
            }

            IntPtr method = ObjC.GetInstanceMethod(ObjC.GetClass("CAMetalLayer"), ObjC.Selector("setDevice:"));

            if (method != IntPtr.Zero)
            {
                setDevice = (delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)ObjC.GetImplementation(method);
                ObjC.SetImplementation(method, (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)&SetDevice);
            }
        }
    }

    [UnmanagedCallersOnly]
    private static void SetDevice(IntPtr layer, IntPtr selector, IntPtr device)
    {
        setDevice(layer, selector, device);

        if (ObjC.Send(layer, "colorspace") == IntPtr.Zero)
        {
            IntPtr name = CoreFoundation.CreateString("kCGColorSpaceSRGB");
            IntPtr space = CoreGraphics.CGColorSpaceCreateWithName(name);
            ObjC.Send(layer, "setColorspace:", space);
            CoreGraphics.CGColorSpaceRelease(space);
            CoreFoundation.CFRelease(name);
        }
    }
}
