namespace LumaTray.Models;

public sealed class AppConfig
{
    public bool EffectEnabled { get; set; } = true;
    public bool StartMinimized { get; set; } = false;
    public string? ActivePresetName { get; set; } = "Neutral (Default)";
    public ColorSettings CurrentSettings { get; set; } = ColorSettings.Neutral();
}
