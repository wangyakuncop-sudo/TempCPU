$ErrorActionPreference = 'Continue'
Add-Type -Namespace K -Name IO -MemberDefinition @'
[DllImport("kernel32", SetLastError=true, CharSet=CharSet.Unicode)] public static extern IntPtr CreateFile(string f, uint a, uint s, IntPtr sd, uint c, uint flags, IntPtr t);
[DllImport("kernel32", SetLastError=true)] public static extern bool DeviceIoControl(IntPtr h, uint code, byte[] inBuf, uint inSize, byte[] outBuf, uint outSize, out uint ret, IntPtr ov);
[DllImport("kernel32")] public static extern bool CloseHandle(IntPtr h);
'@

$access = [uint32]3221225472   # GENERIC_READ(0x80000000) | GENERIC_WRITE(0x40000000)
$h = [K.IO]::CreateFile('\\.\WinRing0_1_2_0', $access, [uint32]3, [IntPtr]::Zero, [uint32]3, [uint32]0, [IntPtr]::Zero)
if ($h -eq [IntPtr](-1) -or $h -eq [IntPtr]::Zero) {
  Write-Output ('OPEN FAILED err=' + [Runtime.InteropServices.Marshal]::GetLastWin32Error())
  exit 1
}
Write-Output ('opened handle=' + $h)

$IOCTL_R = [uint32]2621464900   # 0x9C406144  IOCTL_OLS_READ_PCI_CONFIG
$IOCTL_W = [uint32]2621481288   # 0x9C40A148  IOCTL_OLS_WRITE_PCI_CONFIG

for ($i = 1; $i -le 5; $i++) {
  $wb = New-Object byte[] 12
  [BitConverter]::GetBytes([uint32]0).CopyTo($wb, 0)
  [BitConverter]::GetBytes([uint32]0x60).CopyTo($wb, 4)
  [BitConverter]::GetBytes([uint32]0x59800).CopyTo($wb, 8)
  $r1 = [uint32]0
  $okw = [K.IO]::DeviceIoControl($h, $IOCTL_W, $wb, 12, $null, 0, [ref]$r1, [IntPtr]::Zero)

  $rb = New-Object byte[] 8
  [BitConverter]::GetBytes([uint32]0).CopyTo($rb, 0)
  [BitConverter]::GetBytes([uint32]0x64).CopyTo($rb, 4)
  $ob = New-Object byte[] 4
  $r2 = [uint32]0
  $okr = [K.IO]::DeviceIoControl($h, $IOCTL_R, $rb, 8, $ob, 4, [ref]$r2, [IntPtr]::Zero)

  $v = [BitConverter]::ToUInt32($ob, 0)
  $raw = ($v -shr 21) -band 0x7FF
  $tC = [double]$raw * 0.125
  if (($v -band 0x80000) -ne 0) { $tC -= 49 }
  if (($v -band 0x30000) -eq 0x30000) { $tC -= 49 }
  Write-Output ('#{0}  wr={1} rd={2}  raw=0x{3:X8}  Tctl={4} C' -f $i, $okw, $okr, $v, [math]::Round($tC,1))
  Start-Sleep -Milliseconds 250
}
[K.IO]::CloseHandle($h) | Out-Null
