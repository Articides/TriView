# TriView

A Windows program that opens Word (`.docx`), PowerPoint (`.pptx`) and PDF files in one window, each in its own tab.

![A presentation open in TriView, with its slides in the sidebar and the speaker notes below](docs/slides.png)

Reading one report often means having Word, PowerPoint and a PDF reader open at once. TriView replaces the three. It is a single file of about 1.2 MB that needs no installation, no Office and no added libraries. The code that reads the files, lays out Word pages, draws charts and formulas and paints PDF pages dot by dot is written from scratch in C#, about 24,000 lines of it.

**What you get**

- Word pages laid out with tables, columns, footnotes, headers, pictures, charts and formulas
- Slides with their charts, tables and speaker notes, and a full-screen slideshow
- PDF files with their links, table of contents and see-through colors
- Search with every hit marked, selecting and copying text, printing, zoom, two pages side by side
- Files with a password
- The page you stopped at, when you open a file again
- A light and a dark look

| Start page | Search in a PDF, dark |
| --- | --- |
| ![Start page with the files opened last](docs/start.png) | ![A search in a PDF file with the dark colors](docs/dark.png) |

## Start

Download `TriView.exe` from the [latest release](https://github.com/Articides/TriView/releases/latest) and double-click it. It needs 64-bit Windows 10 or 11 with .NET Framework 4.8, which current versions of Windows include. The program is not signed, so Windows may show a blue warning the first time: choose *More info*, then *Run anyway*.

To build it yourself, run `build.cmd`. It makes `TriView.exe` in a few seconds with the C# compiler that is part of Windows, so nothing else has to be installed.

Open files in any of these ways:

- the **Open** button or `Ctrl+O`
- drag files into the window
- `TriView.exe "first file.docx" "second file.pdf"` on the command line

Each file gets its own tab. A file opened later joins the window that is already there. Three files to try are in the folder [samples](samples).

**Double-click or right-click on a file:** in the menu at the right end of the toolbar, choose *Show in “Open with”…*. TriView then appears in the *Open with* list of Windows. Your standard programs stay as they are until you change them yourself, and the same menu entry takes it back.

## What it opens

| Kind | Endings |
| --- | --- |
| Word | `.docx` `.docm` `.dotx` `.dotm` |
| PowerPoint | `.pptx` `.pptm` `.ppsx` `.ppsm` `.potx` `.potm` |
| PDF | `.pdf` |

Files with a password can be opened too; TriView asks for it. It only reads: your files are never changed, and macros are never run.

## Keys

| Key | What it does |
| --- | --- |
| `Ctrl+O` / `Ctrl+W` | open a file / close the tab |
| `Ctrl+Tab` | next tab |
| `Ctrl+F`, then `F3` / `Shift+F3` | find, next hit, previous hit |
| `Ctrl+G` | go to a page |
| `Page Up` / `Page Down`, `Home` / `End` | scroll, first page / end |
| `Alt+Left` / `Alt+Right` | back / forward after following a link |
| `Ctrl` + mouse wheel, `Ctrl++` / `Ctrl+-` | zoom |
| `Ctrl+0` / `Ctrl+1` / `Ctrl+2` | 100 % / fit width / fit page |
| `Ctrl+R` / `Ctrl+Shift+R` | turn the page right / left |
| `Ctrl+A` / `Ctrl+C` | select all / copy text |
| `Ctrl+P` | print |
| `F4` | sidebar with small pages and table of contents |
| `F5` / `Shift+F5` | slideshow from the start / from this page |
| `F11` | full screen |

In the slideshow: arrow keys, `Space` or a click go on, a number and `Enter` jumps to that slide, `B` makes the screen black, `W` white, `Esc` ends it.

## What it does not do

- It is a viewer: nothing can be edited, and PDF forms cannot be filled in.
- The old formats `.doc` and `.ppt` are not supported.
- Animations, transitions, sound and video in presentations are not played.
- Comments in Word files are not shown. Tracked changes are shown as if they had been accepted.
- If a font is missing on your computer, a similar one is used. Lines can then break in other places than in Word.
- PDF pages are printed as pictures. A PDF file made that way contains no text that could be searched.
- There are no touch gestures. On a touch screen, use the scroll bars and the buttons.

## Where it keeps things

Settings, the list of recent files and a list of your fonts are in `%LOCALAPPDATA%\TriView`. You can delete that folder at any time. To use another folder, for example on a USB stick, set the environment variable `TRIVIEW_FOLDER` to it.

## Colors and lettering

The look follows a steel filing cabinet: green paint, printed labels, white sheets on a grey-green desk. Blue, orange and red only ever say which kind a file is. Yellow marks the main button and what a search found. The line under the toolbar shows how far you have read. The typeface is Bahnschrift, the lettering of German road signs, which comes with Windows.

All colors are in `src/App/Look.cs`, and the shapes of buttons, lists and menus in `src/App/Styles.xaml`.

## For programmers

Close TriView before you run `build.cmd` again.

| Folder | Contents |
| --- | --- |
| `src/Core` | ZIP and XML reading, text direction, the common face of all documents |
| `src/Fonts`, `src/Text` | font files, letter shapes, line breaking |
| `src/Codecs` | picture formats inside PDF files: JPEG, JPEG 2000, JBIG2, fax |
| `src/Data` | tables: names of letters, outlines of ready-made shapes |
| `src/Raster` | drawing of areas and lines, dot by dot (for PDF pages) |
| `src/Draw` | what a Word page or a slide is made of (for drawing, finding and selecting) |
| `src/Pdf` | PDF files |
| `src/Office` | what Word and PowerPoint share: shapes, charts, tables, formulas, colors, passwords |
| `src/Word`, `src/Slides` | page layout of documents, slides |
| `src/App` | window, printing, slideshow |
| `tests` | test program, and Python scripts that write the test files |

`tests\check.cmd` builds the test program, writes about 80 test files to `%TEMP%\triview_tests`, opens all of them and then many deliberately damaged copies. This takes about two minutes and needs Python 3 with the packages NumPy and Pillow.
