using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenAvalon.Web.WebView2.Core.Backends.Apple;

/// <summary>The buttons of an alert or a question of a web page, in the languages below, and in English for the others.</summary>
internal static class ScriptDialogTexts
{
    private static readonly Dictionary<string, (string Ok, string Cancel)> s_texts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = ("OK", "Cancel"),
        ["cs"] = ("OK", "Storno"),
        ["de"] = ("OK", "Abbrechen"),
        ["es"] = ("Aceptar", "Cancelar"),
        ["fi"] = ("OK", "Peruuta"),
        ["fr"] = ("OK", "Annuler"),
        ["hu"] = ("OK", "Mégse"),
        ["it"] = ("OK", "Annulla"),
        ["ja"] = ("OK", "キャンセル"),
        ["ko"] = ("확인", "취소"),
        ["nl"] = ("OK", "Annuleren"),
        ["no"] = ("OK", "Avbryt"),
        ["pl"] = ("OK", "Anuluj"),
        ["pt"] = ("OK", "Cancelar"),
        ["pt-BR"] = ("OK", "Cancelar"),
        ["ro"] = ("OK", "Anulare"),
        ["ru"] = ("ОК", "Отмена"),
        ["sv"] = ("OK", "Avbryt"),
        ["tr"] = ("Tamam", "İptal"),
        ["zh-Hans"] = ("确定", "取消"),
        ["zh-Hant"] = ("確定", "取消"),
    };

    internal static (string Ok, string Cancel) ForCulture(CultureInfo culture)
    {
        for (CultureInfo current = culture; current.Name.Length != 0; current = current.Parent)
        {
            // Norwegian is "nb" or "nn" on a system, and .NET has "no" as their parent only on Windows.
            string name = current.Name is "nb" or "nn" ? "no" : current.Name;
            if (s_texts.TryGetValue(name, out (string Ok, string Cancel) texts)) return texts;
        }

        return s_texts["en"];
    }
}
