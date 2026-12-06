Set sh = CreateObject("WScript.Shell")
Set fso = CreateObject("Scripting.FileSystemObject")
exe = sh.ExpandEnvironmentStrings("%LOCALAPPDATA%") & "\Vencord\bin\StatusFixerHelper.exe"

If fso.FileExists(exe) Then
    sh.Run """" & exe & """", 0, False
Else
    MsgBox "StatusFixerHelper.exe not found. Run Install.bat first.", 16, "StatusFixer"
End If
