namespace Launcher.Services.Interfaces;

public interface IHwidService
{
    /// <summary>
    /// Gets the hardware ID. Generated once and cached.
    /// </summary>
    string GetHwid();

    /// <summary>
    /// Checks if running in a virtual machine.
    /// </summary>
    bool IsVirtualMachine();

    /// <summary>
    /// Gets detailed VM info if detected (for logging).
    /// </summary>
    string? GetVmType();
}
