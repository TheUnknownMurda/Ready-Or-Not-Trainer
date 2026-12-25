using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;

namespace Toc.App;

/// <summary>Dans le XAML, {l:T 'Fermer'} affiche le texte dans la langue choisie et suit ses changements.</summary>
public sealed class TExtension(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider services) =>
        new Binding(nameof(Live.English)) { Source = Live.One, Converter = Live.One, ConverterParameter = text }.ProvideValue(services);

    sealed class Live : INotifyPropertyChanged, IValueConverter
    {
        public static readonly Live One = new();
        public bool English => Lang.English;
        public event PropertyChangedEventHandler? PropertyChanged;

        Live() => Lang.Changed += () => PropertyChanged?.Invoke(this, new(nameof(English)));

        public object Convert(object value, Type type, object text, CultureInfo culture) => T((string)text);
        public object ConvertBack(object value, Type type, object text, CultureInfo culture) => throw new NotSupportedException();
    }
}
