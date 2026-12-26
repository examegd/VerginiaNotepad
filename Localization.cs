using System;
using UnityEngine;
using UnityEngine.Localization.Settings;

namespace VirginiaNotepad;

public static class Localization
{
    public static bool IsRussian
    {
        get
        {
            try
            {
                var locale = LocalizationSettings.SelectedLocale;
                if (locale != null)
                {
                    var code = locale.Identifier.Code;
                    if (!string.IsNullOrEmpty(code))
                        return code.StartsWith("ru", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { }

            return Application.systemLanguage == SystemLanguage.Russian;
        }
    }

    public static string RootGo => IsRussian ? "ИДИ" : "GO";
    public static string RootGuard => IsRussian ? "ОХРАНЯЙ" : "GUARD";
    public static string RootRest => IsRussian ? "ОТДОХНИ" : "REST";

    public static string GoFollow => IsRussian ? "ЗА МНОЙ" : "FOLLOW ME";
    public static string GoStay => IsRussian ? "СЮДА И ЖДИ" : "STAY HERE";
    public static string GoCampfire => IsRussian ? "К КОСТРУ" : "TO CAMPFIRE";
    public static string GoShelter => IsRussian ? "К УБЕЖИЩУ" : "TO SHELTER";

    public static string GuardBase => IsRussian ? "БАЗУ" : "BASE";
    public static string GuardWide => IsRussian ? "ПЕРИМЕТР" : "WIDE";
    public static string GuardMe => IsRussian ? "МЕНЯ" : "ME";
}