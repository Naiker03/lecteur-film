@echo off
cd /d "%~dp0"
set CSC="%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /win32manifest:app.manifest /win32icon:icone.ico
%CSC% /r:System.Web.Extensions.dll /out:..\LecteurFilm.exe LecteurFilm.cs Partage.cs QrCode.cs Telecommande.cs Image.cs Installation.cs Langues.cs LanguesFilms.cs MiseAJour.cs Informations.cs /resource:Langues.txt,langues || exit /b 1
if not exist libmpv.gz powershell -NoProfile -Command "$i=[IO.File]::OpenRead((Resolve-Path '..\libmpv-2.dll'));$o=[IO.File]::Create((Join-Path $PWD 'libmpv.gz'));$g=New-Object IO.Compression.GZipStream($o,[IO.Compression.CompressionLevel]::Optimal);$i.CopyTo($g);$g.Close();$i.Close()" || exit /b 1
%CSC% /out:..\Installer-LecteurFilm.exe /resource:..\LecteurFilm.exe,lecteur /resource:libmpv.gz,libmpv /resource:LICENCE.txt,licence Installateur.cs Installation.cs Langues.cs /resource:Langues.txt,langues
