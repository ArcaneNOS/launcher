using System.Management;
using System.Security.Cryptography;
using System.Text;
using Launcher.Services.Interfaces;

namespace Launcher.Services;

public class HwidService : IHwidService
{
    private string? _cachedHwid;
    private bool? _isVm;
    private string? _vmType;

    public string GetHwid()
    {
        if (_cachedHwid != null)
            return _cachedHwid;

        var components = new StringBuilder();

        // CPU ID
        var cpuId = GetWmiValue("Win32_Processor", "ProcessorId");
        components.Append(cpuId);

        // Motherboard Serial
        var motherboardSerial = GetWmiValue("Win32_BaseBoard", "SerialNumber");
        components.Append(motherboardSerial);

        // BIOS Serial
        var biosSerial = GetWmiValue("Win32_BIOS", "SerialNumber");
        components.Append(biosSerial);

        // First disk serial (physical, not volume)
        var diskSerial = GetFirstDiskSerial();
        components.Append(diskSerial);

        // Hash everything together
        _cachedHwid = ComputeSha256Hash(components.ToString());
        return _cachedHwid;
    }

    public bool IsVirtualMachine()
    {
        if (_isVm.HasValue)
            return _isVm.Value;

        _isVm = DetectVm(out _vmType);
        return _isVm.Value;
    }

    public string? GetVmType()
    {
        if (!_isVm.HasValue)
            IsVirtualMachine();

        return _vmType;
    }

    private bool DetectVm(out string? vmType)
    {
        vmType = null;

        // Check system manufacturer/model
        var manufacturer = GetWmiValue("Win32_ComputerSystem", "Manufacturer")?.ToLowerInvariant() ?? "";
        var model = GetWmiValue("Win32_ComputerSystem", "Model")?.ToLowerInvariant() ?? "";

        // VMware
        if (manufacturer.Contains("vmware") || model.Contains("vmware"))
        {
            vmType = "VMware";
            return true;
        }

        // VirtualBox
        if (manufacturer.Contains("innotek") || model.Contains("virtualbox"))
        {
            vmType = "VirtualBox";
            return true;
        }

        // Hyper-V
        if (manufacturer.Contains("microsoft") && model.Contains("virtual"))
        {
            vmType = "Hyper-V";
            return true;
        }

        // QEMU/KVM
        if (manufacturer.Contains("qemu") || model.Contains("kvm"))
        {
            vmType = "QEMU/KVM";
            return true;
        }

        // Xen
        if (manufacturer.Contains("xen"))
        {
            vmType = "Xen";
            return true;
        }

        // Check BIOS for VM indicators
        var biosVersion = GetWmiValue("Win32_BIOS", "Version")?.ToLowerInvariant() ?? "";
        var biosVendor = GetWmiValue("Win32_BIOS", "Manufacturer")?.ToLowerInvariant() ?? "";

        if (biosVersion.Contains("vbox") || biosVendor.Contains("innotek"))
        {
            vmType = "VirtualBox";
            return true;
        }

        if (biosVersion.Contains("vmware") || biosVendor.Contains("vmware"))
        {
            vmType = "VMware";
            return true;
        }

        // Check for VM-related processes
        var vmProcesses = new[] { "vmtoolsd", "vmwaretray", "vboxservice", "vboxtray", "vmsrvc", "vmusrvc" };
        var processes = System.Diagnostics.Process.GetProcesses();
        try
        {
            var runningProcesses = processes
                .Select(p => p.ProcessName.ToLowerInvariant())
                .ToHashSet();

            foreach (var vmProcess in vmProcesses)
            {
                if (runningProcesses.Contains(vmProcess))
                {
                    vmType = vmProcess.Contains("vbox") ? "VirtualBox" : "VMware";
                    return true;
                }
            }
        }
        finally
        {
            // Dispose all Process objects to release handles
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        return false;
    }

    private string? GetWmiValue(string wmiClass, string property)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT {property} FROM {wmiClass}");
            foreach (var obj in searcher.Get())
            {
                var value = obj[property]?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(value) &&
                    value != "To Be Filled By O.E.M." &&
                    value != "Default string" &&
                    value != "None")
                {
                    return value;
                }
            }
        }
        catch (ManagementException)
        {
            // WMI query failed, continue without this component
        }
        catch (UnauthorizedAccessException)
        {
            // Access denied to WMI, continue without this component
        }

        return null;
    }

    private string? GetFirstDiskSerial()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT SerialNumber FROM Win32_DiskDrive WHERE MediaType LIKE '%hard%' OR MediaType LIKE '%fixed%' OR MediaType LIKE '%SSD%'");

            foreach (var obj in searcher.Get())
            {
                var serial = obj["SerialNumber"]?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(serial))
                    return serial;
            }

            // Fallback: get any disk
            using var fallbackSearcher = new ManagementObjectSearcher("SELECT SerialNumber FROM Win32_DiskDrive");
            foreach (var obj in fallbackSearcher.Get())
            {
                var serial = obj["SerialNumber"]?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(serial))
                    return serial;
            }
        }
        catch (ManagementException)
        {
            // WMI query failed
        }
        catch (UnauthorizedAccessException)
        {
            // Access denied to WMI
        }

        return null;
    }

    private static string ComputeSha256Hash(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        var builder = new StringBuilder();
        foreach (var b in bytes)
        {
            builder.Append(b.ToString("x2"));
        }
        return builder.ToString();
    }
}
