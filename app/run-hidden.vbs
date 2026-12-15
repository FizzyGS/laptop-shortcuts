' Runs a PowerShell script with no window flash. Usage: wscript run-hidden.vbs script.ps1 [args]
Set sh = CreateObject("WScript.Shell")
args = ""
For i = 1 To WScript.Arguments.Count - 1 : args = args & " " & WScript.Arguments(i) : Next
sh.Run "powershell -NoProfile -ExecutionPolicy Bypass -File """ & WScript.Arguments(0) & """" & args, 0, False
