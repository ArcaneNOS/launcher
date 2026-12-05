using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Launcher.Infrastructure.SystemInfo;

public class HwidService
{
    private const int WmiRetryAttempts = 3;
    private static readonly TimeSpan WmiRetryDelay = TimeSpan.FromMilliseconds(250);

    private readonly ILogger<HwidService> _logger;
    private string? _cachedHwid;
    private bool? _isVm;
    private string? _vmType;

    public HwidService(ILogger<HwidService>? logger = null)
    {
        _logger = logger ?? NullLogger<HwidService>.Instance;
    }

    /// <summary>
    ///     Returns a stable machine id, computed once per process. The id is deliberately NOT
    ///     persisted to disk — a stored value would let players spoof it by editing a file.
    ///     Stability across runs comes from the computation itself: components are queried
    ///     with retries (WMI can transiently fail) and disk serials are hashed in sorted
    ///     order (WMI enumeration order is not deterministic).
    /// </summary>
    public string GetHwid()
    {
        if (_cachedHwid != null)
            return _cachedHwid;

        var components = new StringBuilder();

        // CPU ID
        components.Append(GetComponentValue("Win32_Processor", "ProcessorId"));

        // Motherboard Serial
        components.Append(GetComponentValue("Win32_BaseBoard", "SerialNumber"));

        // BIOS Serial
        components.Append(GetComponentValue("Win32_BIOS", "SerialNumber"));

        // All physical disk serials, sorted: taking "the first" disk made the id flip between
        // runs on multi-disk machines. A single-disk machine hashes to the same value as before.
        foreach (var diskSerial in GetDiskSerials())
            components.Append(diskSerial);

        // Hash everything together
        _cachedHwid = ComputeSha256Hash(components.ToString());
        _logger.LogInformation("Hardware id computed: {HwidPrefix}…", _cachedHwid[..12]);
        return _cachedHwid;
    }

    private string? GetComponentValue(string wmiClass, string property)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return QueryWmiValue(wmiClass, property);
            }
            catch (Exception ex) when (IsTransientWmiFailure(ex))
            {
                if (attempt >= WmiRetryAttempts)
                {
                    _logger.LogWarning(
                        ex,
                        "Hardware id component {WmiClass}.{Property} unavailable after {Attempts} attempts; the id may differ from previous runs",
                        wmiClass,
                        property,
                        WmiRetryAttempts);
                    return null;
                }

                Thread.Sleep(WmiRetryDelay);
            }
        }
    }

    private static bool IsTransientWmiFailure(Exception exception)
    {
        return exception is ManagementException or COMException or UnauthorizedAccessException;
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

    /// <summary>Throwing WMI read; callers decide whether to retry or swallow.</summary>
    private static string? QueryWmiValue(string wmiClass, string property)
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

        return null;
    }

    private static string? GetWmiValue(string wmiClass, string property)
    {
        try
        {
            return QueryWmiValue(wmiClass, property);
        }
        catch (Exception ex) when (IsTransientWmiFailure(ex))
        {
            return null;
        }
    }

    private IReadOnlyList<string> GetDiskSerials()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var serials = QueryDiskSerials(
                    "SELECT SerialNumber FROM Win32_DiskDrive WHERE MediaType LIKE '%hard%' OR MediaType LIKE '%fixed%' OR MediaType LIKE '%SSD%'");

                if (serials.Count == 0)
                    serials = QueryDiskSerials("SELECT SerialNumber FROM Win32_DiskDrive");

                return serials
                    .OrderBy(serial => serial, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch (Exception ex) when (IsTransientWmiFailure(ex))
            {
                if (attempt >= WmiRetryAttempts)
                {
                    _logger.LogWarning(
                        ex,
                        "Hardware id disk serials unavailable after {Attempts} attempts; the id may differ from previous runs",
                        WmiRetryAttempts);
                    return Array.Empty<string>();
                }

                Thread.Sleep(WmiRetryDelay);
            }
        }
    }

    private static List<string> QueryDiskSerials(string query)
    {
        var serials = new List<string>();
        using var searcher = new ManagementObjectSearcher(query);
        foreach (var obj in searcher.Get())
        {
            var serial = obj["SerialNumber"]?.ToString()?.Trim();
            if (!string.IsNullOrEmpty(serial))
                serials.Add(serial);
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
