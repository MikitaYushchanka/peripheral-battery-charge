// UI strings. The language follows the Windows display language: Russian for ru, English for everything else.
// To add a language, add a branch to Pick().
using System.Globalization;

static class L
{
    static readonly string Lang = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    static string Pick(string en, string ru)
    {
        return Lang == "ru" ? ru : en;
    }

    public static readonly string Refresh = Pick("Refresh", "Обновить");
    public static readonly string Exit = Pick("Exit", "Выход");
    public static readonly string NoDevices = Pick("No devices found", "Устройства не найдены");
    public static readonly string LogitechMouse = Pick("Logitech mouse", "Мышь Logitech");
    public static readonly string PollError = Pick("polling error", "ошибка опроса");
}
