using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Nacre.Services;

/// <summary>
/// Traductions. Le texte français sert de clé : <c>L.T("Fermer")</c> donne « Close » en anglais.
/// Les traductions sont dans Lang/en.json, zh.json et ru.json (intégrés au programme) ;
/// un texte qui n'y est pas reste en français. <c>{0}</c>, <c>{1}</c>… sont remplacés par les valeurs données.
/// </summary>
public static class L
{
    public static readonly (string code, string name)[] Languages =
    {
        ("fr", "Français"), ("en", "English"), ("zh", "中文"), ("ru", "Русский"),
    };

    private static Dictionary<string, string> _map = new();
    private static bool _hooked;

    /// <summary>Langue en cours : « fr », « en », « zh » ou « ru ».</summary>
    public static string Code { get; private set; } = "fr";

    /// <summary>Culture des dates et des nombres qui va avec la langue.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>« auto » prend la langue de Windows (le français, l'anglais, le chinois ou le russe ; sinon l'anglais).</summary>
    public static string Resolve(string? setting)
    {
        if (!string.IsNullOrEmpty(setting) && setting != "auto" && Languages.Any(l => l.code == setting)) return setting;
        string win = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return Languages.Any(l => l.code == win) ? win : "en";
    }

    public static void Init(string? setting)
    {
        Code = Resolve(setting);
        Culture = CultureInfo.GetCultureInfo(Code switch { "en" => "en-US", "zh" => "zh-CN", "ru" => "ru-RU", _ => "fr-FR" });
        _map = new();
        if (Code == "fr") return;
        try
        {
            using var s = typeof(L).Assembly.GetManifestResourceStream($"Nacre.Lang.{Code}.json");
            if (s != null) _map = JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new();
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>
    /// Traduit tout seul les textes fixes de l'interface au moment où ils s'affichent (textes, boutons, menus,
    /// bulles d'aide) : le code peut rester écrit en français. Les textes liés à des données (noms d'applis…) ne bougent pas.
    /// </summary>
    public static void HookUi()
    {
        if (_hooked || Code == "fr" || _map.Count == 0) return;
        _hooked = true;
        // « SizeChanged » arrive pour chaque élément quand il s'affiche, et de nouveau quand son texte change sa taille
        // (statut réseau, météo…). (« Loaded » ne prévient que les éléments qui l'écoutent eux-mêmes.)
        System.Windows.EventManager.RegisterClassHandler(typeof(System.Windows.FrameworkElement), System.Windows.FrameworkElement.SizeChangedEvent,
            new System.Windows.SizeChangedEventHandler((s, _) => Translate(s as System.Windows.FrameworkElement)), true);
    }

    private static void Translate(System.Windows.FrameworkElement? e)
    {
        if (e == null) return;
        if (e is System.Windows.Controls.TextBlock tb && !System.Windows.Data.BindingOperations.IsDataBound(tb, System.Windows.Controls.TextBlock.TextProperty)
            && _map.TryGetValue(tb.Text, out var t1) && t1.Length > 0) tb.Text = t1;
        if (e is System.Windows.Controls.ContentControl cc && cc.Content is string c && !System.Windows.Data.BindingOperations.IsDataBound(cc, System.Windows.Controls.ContentControl.ContentProperty)
            && _map.TryGetValue(c, out var t2) && t2.Length > 0) cc.Content = t2;
        if (e is System.Windows.Controls.HeaderedItemsControl hi && hi.Header is string h && _map.TryGetValue(h, out var t3) && t3.Length > 0) hi.Header = t3;
        if (e is System.Windows.Window w && _map.TryGetValue(w.Title ?? "", out var t5) && t5.Length > 0) w.Title = t5;
        if (e.ToolTip is string tip && !System.Windows.Data.BindingOperations.IsDataBound(e, System.Windows.FrameworkElement.ToolTipProperty)
            && _map.TryGetValue(tip, out var t4) && t4.Length > 0) e.ToolTip = t4;
    }

    public static string T(string fr) => _map.TryGetValue(fr, out var t) && !string.IsNullOrEmpty(t) ? t : fr;

    public static string T(string fr, params object?[] args)
    {
        try { return string.Format(Culture, T(fr), args); }
        catch (FormatException) { return string.Format(Culture, fr, args); }
    }
}
