using System.IO;
using System.Management;
using System.Security.Cryptography;
using System.Text;
using Launcher.Infrastructure.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Infrastructure.SystemInfo;

public class HwidService
{
    private readonly ILogger<HwidService> _logger;
    private readonly string _persistencePath;
    private string? _cachedHwid;
    private bool? _isVm;
    private string? _vmType;

    public HwidService(ILogger<HwidService>? logger = null, string? persistencePath = null)
    {
        _logger = logger ?? NullLogger<HwidService>.Instance;
        _persistencePath = persistencePath ??
                           Path.Combine(new AppDataPathProvider().ArcaneLauncherFolder, "hwid.dat");
    }

    /// <summary>
    ///     Returns a stable machine id. The id is computed from hardware serials once and then
    ///     persisted: WMI is not deterministic across runs (disk enumeration order varies,
    ///     queries can transiently fail), and a hardware id that drifts between launcher runs
    ///     breaks server-side session validation (token hwid claim vs recorded session hwid).
    /// </summary>
    public string GetHwid()
    {
        if (_cachedHwid != null)
            return _cachedHwid;

        var persisted = TryLoadPersistedHwid();
        var computed = ComputeHwid();

        if (persisted is not null)
        {
            if (!string.Equals(persisted, computed, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning(
                    "Computed hardware id differs from the persisted one (WMI drift); keeping the persisted id so sessions stay stable");
            }

            _cachedHwid = persisted;
            return _cachedHwid;
        }

        TryPersistHwid(computed);
        _cachedHwid = computed;
        return _cachedHwid;
    }

    private string ComputeHwid()
    {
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

        // All physical disk serials, sorted: WMI enumeration order is not stable, so taking
        // "the first" disk made the id flip between runs on multi-disk machines. A machine
        // with a single disk hashes to exactly the same value as before.
        foreach (var diskSerial in GetDiskSerials())
            components.Append(diskSerial);

        // Hash everything together
        return ComputeSha256Hash(components.ToString());
    }

    private string? TryLoadPersistedHwid()
    {
        try
        {
            if (!File.Exists(_persistencePath))
                return null;

            var value = File.ReadAllText(_persistencePath).Trim();
            return IsValidHwid(value) ? value : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void TryPersistHwid(string hwid)
    {
        try
        {
            var directory = Path.GetDirectoryName(_persistencePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllText(_persistencePath, hwid);
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Persisting the hardware id failed; it will be recomputed next run");
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Persisting the hardware id failed; it will be recomputed next run");
        }
    }

    private static bool IsValidHwid(string value)
    {
        return value.Length == 64 && value.All(Uri.IsHexDigit);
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

    private IReadOnlyList<string> GetDiskSerials()
    {
        var serials = QueryDiskSerials(
            "SELECT SerialNumber FROM Win32_DiskDrive WHERE MediaType LIKE '%hard%' OR MediaType LIKE '%fixed%' OR MediaType LIKE '%SSD%'");

        if (serials.Count == 0)
            serials = QueryDiskSerials("SELECT SerialNumber FROM Win32_DiskDrive");

        return serials
            .OrderBy(serial => serial, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static List<string> QueryDiskSerials(string query)
    {
        var serials = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(query);
            foreach (var obj in searcher.Get())
            {
                var serial = obj["SerialNumber"]?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(serial))
                    serials.Add(serial);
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

        return serials;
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
