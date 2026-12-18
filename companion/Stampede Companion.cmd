@echo off
rem Stampede Companion (Buffalo Studios). Double-click this on the computer that runs Plex.
rem It opens the Companion window with administrator permission (Windows asks you first): sharing folders needs it.
powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process powershell -Verb RunAs -ArgumentList '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"%~dp0StampedeCompanion.ps1\"'"
