namespace PcDoctor.Windows.Hardware;

public static class SensorSupport
{
    /// <summary>İşlemci iç sensörünü okuyan imzalı PawnIO sürücüsü kurulu mu? (PC Doctor bunu kendisi kurmaz.)</summary>
    public static bool DriverInstalled => ChipSensors.DriverInstalled;
}
