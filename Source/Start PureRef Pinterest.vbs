Option Explicit
Dim shell, files, script, powershell
Set shell = CreateObject("WScript.Shell")
Set files = CreateObject("Scripting.FileSystemObject")
script = files.BuildPath(files.GetParentFolderName(WScript.ScriptFullName), "PureRef Pinterest.ps1")
If WScript.Arguments.Count > 0 Then
    If LCase(WScript.Arguments(0)) = "--watch" Then
        script = files.BuildPath(files.GetParentFolderName(WScript.ScriptFullName), "Watch PureRef.ps1")
    End If
End If
powershell = shell.ExpandEnvironmentStrings("%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe")
shell.Run """" & powershell & """ -NoProfile -STA -ExecutionPolicy Bypass -File """ & script & """", 0, False
