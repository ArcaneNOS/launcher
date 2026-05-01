use anyhow::{Result, anyhow};
use serde::Deserialize;
use sha2::{Digest, Sha256};
use windows::Win32::Storage::FileSystem::GetVolumeInformationW;
use windows::Win32::System::WindowsProgramming::GetComputerNameW;
use windows::core::{PWSTR, w};
use winreg::RegKey;
use winreg::enums::HKEY_LOCAL_MACHINE;
use wmi::WMIConnection;

#[derive(Debug, Clone, Default)]
pub struct MachineFingerprint {
    pub hwid: String,
    pub is_virtual_machine: bool,
    pub vm_type: Option<String>,
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "PascalCase")]
struct ComputerSystemInfo {
    manufacturer: Option<String>,
    model: Option<String>,
}

pub fn fingerprint_machine() -> Result<MachineFingerprint> {
    let machine_guid = read_machine_guid().unwrap_or_default();
    let computer_name = computer_name().unwrap_or_default();
    let volume_serial = system_volume_serial().unwrap_or_default();
    let (is_virtual_machine, vm_type) = detect_vm().unwrap_or((false, None));

    let mut hasher = Sha256::new();
    hasher.update(machine_guid.as_bytes());
    hasher.update(computer_name.as_bytes());
    hasher.update(volume_serial.to_le_bytes());
    Ok(MachineFingerprint {
        hwid: hex::encode(hasher.finalize()),
        is_virtual_machine,
        vm_type,
    })
}

fn read_machine_guid() -> Result<String> {
    let hklm = RegKey::predef(HKEY_LOCAL_MACHINE);
    let cryptography = hklm.open_subkey("SOFTWARE\\Microsoft\\Cryptography")?;
    let guid: String = cryptography.get_value("MachineGuid")?;
    Ok(guid)
}

fn computer_name() -> Result<String> {
    let mut buffer = [0u16; 256];
    let mut len = buffer.len() as u32;
    unsafe {
        GetComputerNameW(Some(PWSTR(buffer.as_mut_ptr())), &mut len)
            .map_err(|error| anyhow!("GetComputerNameW failed: {error}"))?;
    }
    Ok(String::from_utf16_lossy(&buffer[..len as usize]))
}

fn system_volume_serial() -> Result<u32> {
    let mut serial = 0u32;
    unsafe {
        GetVolumeInformationW(w!("C:\\"), None, Some(&mut serial), None, None, None)
            .map_err(|error| anyhow!("GetVolumeInformationW failed: {error}"))?;
    }
    Ok(serial)
}

fn detect_vm() -> Result<(bool, Option<String>)> {
    let connection = WMIConnection::new()?;
    let mut rows: Vec<ComputerSystemInfo> =
        connection.raw_query("SELECT Manufacturer, Model FROM Win32_ComputerSystem")?;
    let Some(info) = rows.pop() else {
        return Ok((false, None));
    };

    let manufacturer = info.manufacturer.unwrap_or_default().to_ascii_lowercase();
    let model = info.model.unwrap_or_default().to_ascii_lowercase();

    let vm_type = if manufacturer.contains("vmware") || model.contains("vmware") {
        Some(String::from("VMware"))
    } else if manufacturer.contains("innotek") || model.contains("virtualbox") {
        Some(String::from("VirtualBox"))
    } else if manufacturer.contains("microsoft") && model.contains("virtual") {
        Some(String::from("Hyper-V"))
    } else if manufacturer.contains("qemu") || model.contains("kvm") {
        Some(String::from("QEMU/KVM"))
    } else if manufacturer.contains("xen") {
        Some(String::from("Xen"))
    } else {
        None
    };

    Ok((vm_type.is_some(), vm_type))
}
