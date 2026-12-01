using System.Globalization;

namespace Reeve.Discovery.Host.Providers;

// Text that a device or a host on the network chooses, such as an SSDP header or a USB descriptor string.
internal static class DeviceText
{
    // False for text over maxLength or with a control character (CR, LF, ESC, NUL), an invisible formatting
    // character (a bidi override, a zero-width space) or a line or paragraph separator, any of which could forge or
    // disguise a line in a log or a name in a UI.
    public static bool IsSafe(string value, int maxLength) =>
        value.Length <= maxLength && !value.Any(IsUnsafe);

    private static bool IsUnsafe(char c) => char.GetUnicodeCategory(c) is
        UnicodeCategory.Control or UnicodeCategory.Format or
        UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
}
