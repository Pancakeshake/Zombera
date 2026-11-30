' Launch-OrchHub.vbs - Windowless launcher for Zombera Grand Orchestrator Hub.
' Runs the compiled ZomberaOrchHub.dll under Microsoft-signed dotnet.exe (so security shields
' never block SQLite or WebView2 writes) with zero console flash.
Set fso = CreateObject("Scripting.FileSystemObject")
scriptDir = fso.GetParentFolderName(WScript.ScriptFullName)
repoRoot = fso.GetParentFolderName(fso.GetParentFolderName(scriptDir))
dllPath = fso.BuildPath(scriptDir, "dist\ZomberaOrchHub.dll")
Set shell = CreateObject("WScript.Shell")
shell.CurrentDirectory = repoRoot
args = ""
If WScript.Arguments.Count > 0 Then
    For i = 0 To WScript.Arguments.Count - 1
        args = args & " " & WScript.Arguments(i)
    Next
End If
cmd = """C:\Program Files\dotnet\dotnet.exe"" """ & dllPath & """" & args
shell.Run cmd, 0, False
