using Avalonia.Data.Converters;
using EngelsizDPI.ViewModels;

namespace EngelsizDPI.Views;

public static class Converters
{
    public static readonly FuncValueConverter<PackStatus, string> PackStatusText = new(s => s switch
    {
        PackStatus.Testing => "Deneniyor",
        PackStatus.Open => "Açık",
        PackStatus.Blocked => "Açılmıyor",
        _ => "",
    });
}
