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
using ShareX.AvaloniaUI.MacOS;
using System;
using System.Security.Cryptography;
using System.Text;

namespace ShareX.HelpersLib;

/// <summary>
/// macOS counterpart of the Windows Data Protection API: AES-GCM with a random key that is kept in the user's login keychain.
/// </summary>
public static class DPAPI
{
    private static readonly Lazy<byte[]> Key = new(() => MacOSNative.TryGetSettingsKey(out byte[] key) ? key :
        throw new CryptographicException("The ShareX encryption key could not be read from the keychain."));

    // Layout: nonce, tag, ciphertext.
    public static string Encrypt(string stringToEncrypt)
    {
        byte[] text = Encoding.UTF8.GetBytes(stringToEncrypt);
        int nonceSize = AesGcm.NonceByteSizes.MaxSize, tagSize = AesGcm.TagByteSizes.MaxSize;
        byte[] result = new byte[nonceSize + tagSize + text.Length];
        Span<byte> nonce = result.AsSpan(0, nonceSize);
        RandomNumberGenerator.Fill(nonce);
        using AesGcm aes = new(Key.Value, tagSize);
        aes.Encrypt(nonce, text, result.AsSpan(nonceSize + tagSize), result.AsSpan(nonceSize, tagSize));
        return Convert.ToBase64String(result);
    }

    public static string Decrypt(string encryptedString)
    {
        ReadOnlySpan<byte> data = Convert.FromBase64String(encryptedString);
        int nonceSize = AesGcm.NonceByteSizes.MaxSize, tagSize = AesGcm.TagByteSizes.MaxSize;
        if (data.Length < nonceSize + tagSize) throw new CryptographicException("The encrypted value is too short.");
        byte[] text = new byte[data.Length - nonceSize - tagSize];
        using AesGcm aes = new(Key.Value, tagSize);
        aes.Decrypt(data[..nonceSize], data[(nonceSize + tagSize)..], data.Slice(nonceSize, tagSize), text);
        return Encoding.UTF8.GetString(text);
    }
}
