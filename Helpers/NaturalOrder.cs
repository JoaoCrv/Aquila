using System.Globalization;

namespace Aquila.Helpers;

/// <summary>
/// Names in the order a person counts them: "Core #2" before "Core #10", where a plain comparison puts
/// "#10" first because '1' comes before '2'. Case is ignored and letters follow the user's language, as
/// the preset and theme lists already did (.NET 10's NumericOrdering).
/// </summary>
public static class NaturalOrder
{
    public static readonly StringComparer Names =
        StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);
}
