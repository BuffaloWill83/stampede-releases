@echo off
rem Builds "Stampede Companion.exe" with the compiler that comes with Windows.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ "/out:Stampede Companion.exe" /win32icon:logo.ico /resource:mascot.png,mascot.png /r:System.Web.Extensions.dll /r:System.ServiceProcess.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll Agent.cs Program.cs Window.cs
