@echo off
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /target:winexe /optimize+ /out:"%~dp0TecladoFix.exe" "%~dp0Program.cs"
if %errorlevel% equ 0 (
    echo Compilacion completada correctamente: TecladoFix.exe
) else (
    echo Error durante la compilacion.
)
pause
