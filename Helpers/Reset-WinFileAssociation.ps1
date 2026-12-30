[CmdletBinding(SupportsShouldProcess)]
param()

$ErrorActionPreference = 'Stop'
$progId = 'FlashMemo.FlamePackage'
$extension = '.flamePKG'
$extensionPath = "Software\Classes\$extension"
$capabilitiesPath = 'Software\FlashMemo\Capabilities'
$registry = [Microsoft.Win32.Registry]::CurrentUser
$changed = $false

function Remove-RegistrationValue {
    param([string]$Path, [string]$Name, [string]$ExpectedValue)

    $key = $registry.OpenSubKey($Path, -not $WhatIfPreference)
    if ($null -eq $key) { return $false }
    try {
        if ($key.GetValue($Name) -ne $ExpectedValue) { return $false }

        $label = if ($Name) { $Name } else { '(Default)' }
        if ($PSCmdlet.ShouldProcess("HKCU\$Path [$label]", 'Remove FlashMemo registration value')) {
            $key.DeleteValue($Name, $false)
            return $true
        }

        return $false
    }
    finally { $key.Dispose() }
}

# Shared keys can also contain registrations from other applications.
if (Remove-RegistrationValue $extensionPath '' $progId) { $changed = $true }
if (Remove-RegistrationValue "$extensionPath\OpenWithProgIds" $progId '') { $changed = $true }
if (Remove-RegistrationValue 'Software\RegisteredApplications' 'FlashMemo' $capabilitiesPath) { $changed = $true }

# These two keys are created and owned by FlashMemo.
foreach ($path in @("HKCU:\Software\Classes\$progId", "HKCU:\$capabilitiesPath")) {
    if ((Test-Path -LiteralPath $path) -and $PSCmdlet.ShouldProcess($path, 'Remove FlashMemo registration key')) {
        Remove-Item -LiteralPath $path -Recurse
        $changed = $true
    }
}

if ($changed) {
    if (-not ('FlashMemoAssociationReset.Shell' -as [type])) {
        Add-Type -Namespace FlashMemoAssociationReset -Name Shell -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("shell32.dll")]
public static extern void SHChangeNotify(int eventId, uint flags, System.IntPtr item1, System.IntPtr item2);
'@
    }
    [FlashMemoAssociationReset.Shell]::SHChangeNotify(0x08000000, 0, [IntPtr]::Zero, [IntPtr]::Zero)
    Write-Output 'Cleared FlashMemo registration for the current Windows user.'
}
elseif (-not $WhatIfPreference) {
    Write-Output 'FlashMemo registration was already clear for the current Windows user.'
}