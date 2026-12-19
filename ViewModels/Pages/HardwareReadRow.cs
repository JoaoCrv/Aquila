using Aquila.Services.LibreHardwareMonitor;
using Wpf.Ui.Controls;

namespace Aquila.ViewModels.Pages;

/// <summary>One switch under Settings → Hardware → What Aquila reads (#66). The page writes the whole set when any
/// switch moves, so a row only says that it moved.</summary>
public partial class HardwareReadRow(HardwareGroup group, bool on, Action moved) : ObservableObject
{
    public HardwareGroup Group { get; } = group;

    /// <summary>The Sensor explorer's icons for the same kinds of hardware; Storage24 for drives, as the rail has it.</summary>
    public SymbolRegular Icon => Group.Key switch
    {
        "Cpu" => SymbolRegular.Molecule24,
        "Gpu" => SymbolRegular.DrawImage24,
        "Memory" => SymbolRegular.Ram20,
        "Motherboard" => SymbolRegular.Grid28,
        "Storage" => SymbolRegular.Storage24,
        "Network" => SymbolRegular.NetworkCheck24,
        "Battery" => SymbolRegular.Battery924,
        "Controller" => SymbolRegular.WeatherSnowflake24,
        "Psu" => SymbolRegular.PlugConnected24,
        _ => SymbolRegular.Flash24,
    };

    [ObservableProperty]
    private bool _isOn = on;

    partial void OnIsOnChanged(bool value) => moved();
}
