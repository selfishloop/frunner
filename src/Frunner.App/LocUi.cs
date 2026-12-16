using System.Runtime.CompilerServices;
using Frunner.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Frunner.App;

/// <summary>
/// XAML'deki sabit Türkçe metinleri (TextBlock, düğme, anahtar, ipucu…) şimdiki dile çevirir; dil canlı değişince yeniden çevirir.
/// XAML'e dokunmak gerekmez: metnin kendisi sözlük anahtarıdır (<see cref="Loc.T"/>). Her öğenin özgün (Türkçe) metni saklanır,
/// böylece Türkçe ↔ English arasında istenen kadar gidip gelinir. Kod tarafından sonradan yazılan dinamik metinlere (sözlükte olmayanlara) dokunmaz.
/// </summary>
static class LocUi
{
    sealed class Memory
    {
        public readonly Dictionary<string, (string Original, string Shown)> Props = new(StringComparer.Ordinal);
    }

    static readonly ConditionalWeakTable<DependencyObject, Memory> Remembered = new();

    public static void Apply(DependencyObject root) => Walk(root);

    static void Walk(DependencyObject d)
    {
        switch (d)
        {
            case TextBlock tb:
                Translate(d, "Text", tb.Text, v => tb.Text = v);
                break;
            case ToggleSwitch ts:
                if (ts.Header is string header) Translate(d, "Header", header, v => ts.Header = v);
                if (ts.OnContent is string on) Translate(d, "On", on, v => ts.OnContent = v);
                if (ts.OffContent is string off) Translate(d, "Off", off, v => ts.OffContent = v);
                break;
            case TextBox box:
                Translate(d, "Placeholder", box.PlaceholderText, v => box.PlaceholderText = v);
                if (box.Header is string boxHeader) Translate(d, "Header", boxHeader, v => box.Header = v);
                break;
            case ContentControl cc when cc.Content is string content:
                Translate(d, "Content", content, v => cc.Content = v);
                break;
        }
        if (d is FrameworkElement fe)
        {
            if (ToolTipService.GetToolTip(d) is string tip) Translate(d, "Tip", tip, v => ToolTipService.SetToolTip(d, v));
            var name = AutomationProperties.GetName(d);
            if (!string.IsNullOrEmpty(name)) Translate(d, "Automation", name, v => AutomationProperties.SetName(d, v));
        }
        int count = VisualTreeHelper.GetChildrenCount(d);
        for (int i = 0; i < count; i++) Walk(VisualTreeHelper.GetChild(d, i));
    }

    /// <summary>
    /// Özgün (Türkçe) metni hatırlar. Şu anki değer özgün ya da en son gösterilen çeviriyse yeni dile çevrilir; ikisi de değilse
    /// (kod başka bir şey yazmış) dokunulmaz.
    /// </summary>
    static void Translate(DependencyObject d, string prop, string current, Action<string> set)
    {
        if (string.IsNullOrEmpty(current)) return;
        var memory = Remembered.GetOrCreateValue(d);
        if (!memory.Props.TryGetValue(prop, out var state)) state = (current, current);
        else if (current != state.Original && current != state.Shown) state = (current, current); // kod yeni metin yazdı: bunu yeni özgün say
        var target = Loc.T(state.Original);
        memory.Props[prop] = (state.Original, target);
        if (target != current) set(target);
    }
}
