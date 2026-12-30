@echo off
rem Builds the test program, writes test files, opens all of them and then many damaged copies.
rem Needs Python 3 with numpy and Pillow. Everything it writes goes to %TEMP%\triview_tests.
setlocal
cd /d "%~dp0"
set T=%TEMP%\triview_tests
set TRIVIEW_FOLDER=%T%\settings
set PYTHONIOENCODING=utf-8
set BAD=
call "%~dp0build.cmd" || exit /b 1
cd /d "%~dp0"
echo Writing test files
for %%G in (docx pptx pdf samples) do python gen_%%G.py "%T%\%%G" >nul || exit /b 1
python gen_deep.py "%T%" "%T%\deep" >nul || exit /b 1
if not exist "%T%\plain" mkdir "%T%\plain"
copy /y "%T%\docx\01_text.docx" "%T%\plain" >nul
copy /y "%T%\pptx\01_placeholders.pptx" "%T%\plain" >nul
python gen_locked.py "%T%\locked" "%T%\plain\01_text.docx" "%T%\plain\01_placeholders.pptx" >nul || exit /b 1
echo Opening all of them
.\tv.exe stack 4096 "%T%\docx" "%T%\pptx" "%T%\pdf" "%T%\samples" "%T%\deep" || set BAD=1
echo Files with a password
.\tv.exe locks "%T%\locked" "%T%\plain" || set BAD=1
echo Damaged files, about a minute
.\tv.exe fuzz "%T%\pdf" 20 %RANDOM% || set BAD=1
.\tv.exe officefuzz "%T%\docx" 15 %RANDOM% || set BAD=1
.\tv.exe officefuzz "%T%\pptx" 15 %RANDOM% || set BAD=1
.\tv.exe lockfuzz "%T%\locked" 10 %RANDOM% || set BAD=1
if defined BAD (echo Something went wrong, see above. & exit /b 1)
echo Everything is fine.
