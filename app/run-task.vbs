' Starts one of our scheduled tasks with no window. Usage: wscript run-task.vbs TaskName
CreateObject("WScript.Shell").Run "schtasks /run /tn ""\LaptopShortcuts\" & WScript.Arguments(0) & """", 0, False
