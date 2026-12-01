using System.Globalization;
using System.Text;

namespace Reeve.Discovery.Host.Providers;

// Text that a device or a host on the network chooses, such as an SSDP header or a USB descriptor string.
internal static class DeviceText
{
    // False for text over maxLength or with a control character (CR, LF, ESC, NUL), an invisible formatting
    // character (a bidi override, a zero-width space) or a line or paragraph separator, any of which could forge or
    // disguise a line in a log or a name in a UI.
    // It classifies whole code points, so a formatting character outside the Basic Multilingual Plane, such as a
    // Unicode tag character, is caught too.
    public static bool IsSafe(string value, int maxLength)
    {
        if (value.Length > maxLength)
        {
            return false;
        }

        foreach (var rune in value.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or
                UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                return false;
            }
        }

        return true;
    }
}
