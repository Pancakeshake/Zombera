param([string] $PowerShellExe, [string] $FakeWorker, [string] $TaskFile,
      [string] $LabRoot, [string] $WorkDir)
$ErrorActionPreference = 'Stop'
$args = @('-NoProfile','-ExecutionPolicy','Bypass','-File',$FakeWorker,'-TaskFile',$TaskFile,
    '-LabRoot',$LabRoot,'-WorkDir',$WorkDir,'-Role','worker','-Address','held-fixture-worker')
$null = Start-Process -FilePath $PowerShellExe -ArgumentList $args -WorkingDirectory $WorkDir -WindowStyle Hidden -PassThru
exit 0
