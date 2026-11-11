using Avalonia.Data.Converters;
using Ayikla.Core.Files;

namespace Ayikla.App.Controls;

public static class PhotoKindConverters
{
    public static readonly IValueConverter IsPair =
        new FuncValueConverter<PhotoKind, bool>(kind => kind == PhotoKind.RawPlusJpeg);
}
