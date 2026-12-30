## 2027.1.0

- OneWare Studio now uses calendar versioning (`YYYY.N.patch`)
- Updated to .NET 11 and Avalonia 12.2, including the new window decorations
- Updated OpenCV to OpenCvSharp5 5.1
- New compact window layout: title bar, menu and toolbar share one row, tool windows open and close from icons at the
  window edges, and the status bar shows the path of the open file. The previous layout is still available under
  Settings > General > Appearance > Window Layout ("Classic")
- On Linux, windows now have the same title bar as on Windows instead of the one of the desktop environment. The
  previous title bar is still available under Settings > General > Appearance > Use System Title Bar
- Added an experimental setting to use Wayland directly instead of XWayland (Settings > Experimental > Environment)
- Menus, flyouts, tooltips, notifications and the command palette are translucent and blur what is behind them, and
  the bottom of the window has a soft glow in the accent color. This can be turned off under Settings > General > Appearance > Transparency Effects
- On Linux with X11, selecting text in the editor and clicking with the middle mouse button inserts it
- Cleaner status bar: it no longer is a strip in the accent color, and only shows what applies to the open file
- The browser version works again and highlights VHDL and Verilog
- New splash screen
- VCD files load many times faster, and use several threads by default
- FST and GHW files open in the waveform viewer instead of GTKWave. GHW files also show enumerations, records and arrays.
  GTKWave is still available in the context menu of the file
- Records and arrays in GHW files can be added as one signal and expanded in the waveform viewer. The new object view shows
  all their values at the marker, arrays as a table
- Values with a physical type such as `time` are shown with their unit
- Fixed VCD files from Icarus Verilog and Verilator that did not open or showed `x` and `z` as `0`
- Added a "System" theme that follows the operating system, and a selectable accent color
- Extensions that use functions missing in this version are now detected before they are loaded, and the report
  lists what is missing
- Extensions now ship an `oneware-plugin.json` manifest instead of `compatibility.txt`. Extensions built for 1.x
  are not loaded and need an update for 2027.1
- Extensions built for a 2027 release keep working on all later 2027 releases
- Added commands to the Copilot chat: type `/` for a list with completion, for example `/remote on`, `/compact`,
  `/context` or `/review`, and to run skills
- The markdown editor and its preview scroll together, in both directions, and a toolbar adds buttons for headings,
  bold (`Ctrl+B`), italic (`Ctrl+I`), code, links, lists, tasks and quotes. The layout chosen last is remembered
- Rendered Markdown (preview, chat, changelog and package pages) has a new, cleaner look similar to GitHub. Task lists
  show check boxes, notes such as `> [!NOTE]` and `> [!WARNING]` are highlighted, and numbered lists keep their
  first number
- Plugin development: the new `OneWare.Plugin.Sdk` sets up plugin projects, starts OneWare Studio with the plugin on
  `dotnet run`, creates the release files and can build plugins against an OneWare checkout without NuGet packages
- `--modules` accepts several plugin folders separated by `;`, and they replace installed plugins with the same id
- Removed APIs that were marked obsolete in 1.x. See the plugin migration guide in `docs/PluginDevelopment.md`
- The project explorer shows hidden files such as `.gitignore` dimmed, and a button next to the search box hides
  them. Files of version control systems and the operating system (`.git`, `.DS_Store`, `Thumbs.db`) never show up
- The project explorer no longer opens folders by itself when files change on disk, and open tabs follow renamed
  files and folders
- Fixed folders in the project explorer that looked open but did not show their files, for example after opening them
  with the arrow keys
- Files with unsaved changes are no longer reloaded silently when another program changes them, OneWare asks first
- Files keep their encoding when they are saved, including files that are not UTF-8
- Find and replace now uses the text of open files with unsaved changes, updates when a search option changes and
  no longer blocks the window in large projects
- Package updates only replace the installed version once the new one is downloaded, and failed downloads leave
  nothing behind
- Project files with errors are no longer replaced by an empty project, and creating an FPGA project no longer
  overwrites an existing one
- The constraint editor no longer switches to another board when the board of the project is missing
- Fixed icons sometimes missing in the project explorer
- The description next to the code completion list stays next to the selected entry, and the list no longer covers the
  current line at the bottom of the window
- Added an "Update Project" button next to the current Git branch, which pulls incoming commits and shows how many
  there are
- Improved source control panel: push or publish next to the branch, amend the last commit, "Commit and Push",
  `Ctrl+Enter` to commit, files sorted from A to Z, one badge for a branch and its remote, and new branches from any
  commit in the graph
- Redesigned the notifications that slide in: compact cards with an icon for the type and a bar for the remaining
  time. They stay open while the pointer is over them
- Fixed errors about unmatched paths when switching the Git branch while comparison tabs are open
- F11 toggles full screen. The title bar no longer covers the tool windows there and has a button to leave it
- Windows no longer have rounded corners while they are maximized, snapped or in full screen
- Fixed a crash at startup when a recent project has a very long name
- Fixed changes in large files not being marked as unsaved
- Fixed an error in the output when extensions are refreshed while others are being installed
- Fixed a crash when two instances with separate data folders start at the same time
- Fixed removed keyboard shortcuts coming back after a restart
- Fixed backups of unsaved files not being offered after a crash in some cases
- Fixed "Discard", "Stage" and "Unstage" also affecting other files when a file name contains `[`, `*` or `?`
- Fixed accepting merge conflicts removing characters around the conflict, and conflicts in the first line being
  ignored
- Fixed "Stage All" and "Commit All" failing when the project contains another Git repository, and "Discard" failing
  while there are merge conflicts
- Fixed empty comparisons for files with a single line
- Fixed a crash on Linux and macOS when a push is rejected
- Fixed shells continuing to run on Linux and macOS after their terminal was closed
- Fixed the serial monitor crashing when a device is unplugged, and its command history
- Fixed pausing a program in the debugger on Windows, breakpoints that were removed while the program runs, and GDB
  continuing to run after closing the Studio
- Improved performance of the output with a large amount of text

## 1.0.48

- Added netlist-based pin planning: the constraint editor can now take the signals from the elaborated design, so ports that depend on defines or parameters (e.g. FemtoRV configurations) can be assigned
- Fixed the project explorer not showing existing files when creating an FPGA project in an existing folder
- Fixed cloud login from the command line interface
- Studios started with their own `--oneware-appdata-dir` now run as a separate instance instead of forwarding to the default one
- The Windows uninstaller now also removes the local cache
- Added a fallback to the win-x64 build of native tools when no native package exists for the current platform

## 1.0.47

- Added a command line interface (`oneware`) to manage extensions, log in to the cloud and stop the running Studio, which plugins can extend with their own commands
- Added C/C++ software projects (`.swproj`) with build, run and debug actions in the project toolbar
- Added a GDB debugger with breakpoints in the editor margin, an execution line marker, variable values on hover and views for variables, registers, memory and breakpoints
- Values of variables, registers and memory can be edited while the debugger is paused
- Extensions can now depend on other extensions, which are installed automatically, and removing an extension also offers to remove the extensions that need it
- Added a copy button and a "Copy Message" context menu entry to AI chat messages
- The Copilot auto model routing now offers the tiers available to your account, including HydraFusion, and shows the Fusion review steps in the chat
- Images returned by tools, such as screenshots from MCP servers, are now shown in the AI chat and can be opened or saved
- Enabled the Yosys flow for Gowin boards
- Fixed a crash when selecting text across a table in Markdown views
- Fixed a crash while highlighting text in the editor
- Fixed pasting images into the AI chat on macOS
- Fixed a duplicated message when steering the AI while another message is queued

## 1.0.45

- Added a Fast option to the Copilot auto model routing for lower latency
- Tools added by plugins while a chat is open are now available to the AI without starting a new chat
- The OneWare Agents chat now also requires the latest Copilot CLI and explains why it needs the CLI even though no GitHub account is required
- Chats from older versions can be opened again from the chat history

## 1.0.44

- Added multiple parallel AI chats, each with its own model, plus a chat overview page to switch between them
- "Allow in this chat" approvals now only apply to the current chat, and for terminal commands only to the approved command
- The chat overview now shows how many files the AI changed in each chat
- Added a live activity status in the chat showing which tools the AI is currently running
- AI terminal commands now run in the correct working directory and long outputs are trimmed to the relevant start and end
- The active file attachment in the chat can now be toggled and is only included by default when text is selected
- Connection problems in the chat are now shown inline with a retry link
- Improved sub agent messages in the chat
- Fixed the conversation not staying scrolled to the end while tool output grows
- Fixed icon sizes in the account settings

## 1.0.43

- Added a confirmation dialog before removing a package
- Improved formatting of the package update prompt shown when updating the IDE
- Improved light mode colors
- Fixed the UI lagging while downloading large packages such as the OSS CAD Suite
- Fixed the UI freezing while removing large packages
- Fixed package downloads failing when the package source URL ends with a slash

## 1.0.42

- New: OneWare Cloud AI provider for Copilot, with Compute Credits, plan gating and an improved browser login/logout
- Added AI planning mode that proposes a plan for review before making changes
- Added AI sub agents, including their own chat messages and progress display
- Added /remote command to toggle a remote Copilot session
- Copilot can now view images
- Added Python Pyrefly language server with automatic installation and workspace interpreter selection
- Added Python indentation support
- Waveform viewer: multi-selection, separators, a persistent second marker for deltas, jump to next/previous edge and saving/loading signal profiles
- Editor shortcuts (AvaloniaEdit) can now be rebound in the key binding settings
- Find in Files replace now supports regex capture groups
- Tool Engine: background process support and configurable execution strategies for plugins
- Reworked the Package Manager UI with featured packages, faster list updates and better filtering
- Improved Git support: safer commit, discard and sync workflows, more reliable refresh and staged diffs
- Improved the diff comparison control
- Added Copy Path to the Project Explorer and document tabs
- Open documents are now shown in the Copilot attachments by default
- Reworked UI styling with a shared design system, refreshed icons and toggle switch settings
- New splash screen and faster app startup
- Updates and downloads are now served from cdn.one-ware.com, so they also work where GitHub is blocked
- More reliable language server auto downloads
- Updated ONNX Runtime to 1.28, OpenCvSharp, Avalonia to 11.3.22 and AvaloniaEdit to 11.3.20
- Fixed undo/redo toolbar buttons
- Fixed session restore and reopening docked panels
- Fixed prerelease package visibility and update version resolution
- Fixed a possible crash when showing a message box

## 1.0.31

- Fix preventing plugin updates forcing a restart
- Fix plugin removals forcing package manager viewmodel reconstruction

## 1.0.30

- Huge LSP Support improvements (Benefitting all languages)
- Improved Markdown Styling
- Added Verilator simulator and improved Verilog / SystemVerilog support
- Added FPGA AI skills for projects, toolchains and simulations
- Added Go to Symbol
- Added Accept All for AI edits and a copy button in the AI chat
- Breakpoints now sit on the line number margin and can be restricted per file type
- Renamed the Pin Planner to Constraint Editor
- More robust native tool downloads and plugin updates
- Fixed prerelease packages showing as unavailable and not being removable
- Fixed a crash in the Problems list
- Fixed resuming the cloud login after a host change
- Fixed opening files from a link being handled twice
- Fixed windows stealing focus when a document opens in the background

## 1.0.28

- Add possibility to add custom AI Agents and Skills
- Add TypeScript / Javascript Support

## 1.0.26

- Add option to the Windows Installer to remove all user data when uninstalling
- Add possibility to install default configurations using oneware://config links
- Removed Deployment defaults
- Silence some warnings when GitHub Servers are down

## 1.0.25

- Add JavaScript/TypeScript language support (native tsc language server, auto-downloadable)
- Support language servers that only provide pull diagnostics (textDocument/diagnostic)
- Improve Copilot Terminal Handling in Windows
- Add possibility to add default startup configuration

## 1.0.24

- Improve Copilot Terminal Handling
- Add TIFF Support for Image Viewer
- Fix CCF-File Convert
- Add possibility to set runtime arguments by file

## 1.0.23

- Fix Verilog Node Extractor Issue
- Improve Package Manager speed and handling
- Fix broken scroll in VCD Viewer
- Add option to override the default package source for the Package Manager

## 1.0.22

- Relicensed ONE WARE Studio from GPL-3.0 to Apache-2.0 (added THIRD-PARTY-NOTICES)
- Reworked Search List with a virtualized list for better performance
- Improved AI Chat performance through message virtualization
- Copilot now uses the built-in terminal
- Prevent Copilot from breaking incremental edits and from using its own file edit tool
- Fix Copilot markdown rendering bug
- Fix corrupt dock layouts (stray root host window, unresolved dockable types)
- Fix tool windows not rendering on reopen after closing all (#258)
- Update SharpCompress

## 1.0.21

- Copilot support for queuing multiple requests and steering the conversation
- Copilot adds visual support for attachments
- Fix Copilot "Allow for Session" option
- Adjust Copilot for Token based billing
- Fix AI Chat Autoscroll
- Invert Yosys Verbose option
- Fix Yosys aborting on warnings
- Allow selecting TopEntity in Project Explorer (right click on file)

## 1.0.20

- Yosys will always find ghdl generated verilog files now, even if they are excluded

## 1.0.19

- Reworked Project Settings
- TopEntity is no longer a file but a real entity
- Update Copilot Integration
- Improved Update Notifictions
- Auto reloading packages after installing them
- Fix PreCompileSteps
- Fix bug where yosys toolchain would add one file twice
- Rename "fpga" Property to "board"
- Improved Verilog Support
- Drastically improved rendering performance for large files

## 1.0.16

- Add "oneware" command to windows installer
- Enhanced Verilog Simulator
- Added baud rate 74880
  
## 1.0.15

- Fix VCD Parsing cases
- Adjust ColorPicker Style
- Update Copilot Integration
- Fix Add Signal button in VCD Viewer
- Simplify Login Token Refresh Flow

## 1.0.14

- Update OSS CAD Suite
- Fix DLL Import Resolver for some plugins

## 1.0.13

- Fix Login to ONE WARE Cloud for MacOS

## 1.0.12

- Added device option for OpenVINO Onnx Runtime Provider
- Fix PackageService not loading if there is a broken value in custom sources setting
  
## 1.0.11

- Futher adjustments for new Auth System
  
## 1.0.10

- Prevent logout on disconnect
  
## 1.0.9

- Change Login flow (required to use OneWare Cloud)

## 1.0.8

- Fix Copilot Login issues
- Add Chat History Feature
- Improved Codec support for Linux OpenCV VideoWriter
- Improved handling when the IDE does not have access to the internet

## 1.0.7

- Improve OpenCV Runtime codec support
- Add optional ONNX Runtime bootstrapper and runtime packages
- Add cancellation to package installs
- PackageService additions and improvements

## 1.0.4

- Fix incomplete completionoffset
- Update clangd
- Increase default limit before cutting editing features in large files
  
## 1.0.3

- Styling adjustments for docking system
- Update OSS CAD SUITE

## 1.0.2

- Setting improvements
- Copilot Update + Handling improvements

## 1.0.1

- Copilot improvements and confirmation dialogues for sensitive actions
- Windows Terminal fixes
  
## 1.0.0

**This update breaks compatibility with existing plugins**

- New improved module loading system and dependency injection
- New Project System (huge performance improvements with big projects)
- AI Chat with integrated Copilot
- Search and Replace improvements
- Better global command system (CTRL + T)
- Setting Validation System+
- VCD Viewer improvements and bugfixes
- Added support for Windows ARM
- Terminal Integration fixes and improvements
- Unified Styles

## 0.21.28.0

**The next update (1.0) will be a big rework of the plugin system and breaks compatibility with existing updates**

- Minor Bugfixes and ToolService Integration
- Add command line arguments to gtkwave call
- Fix restart feature for Flatpaks
- Add possibility to show validation warnings for settings

## 0.21.27.0

- Add Linux Arm Version (Flatpak, Snap, .tar.gz)
- Add OpenCV runtime for linux with bundled FFMPEG (for mp4 input)

## 0.21.26.0

- Use Single Instance to open Files / URLs.

## 0.21.25.0

- Add option for automatic restart after Plugin Updates
- Add option to automatically install Plugins

## 0.21.24.0

- Allow login with browser
- Add Advanced Combobox (for title, value pairs)
- New optional email field for Feedback Tool

## 0.21.23.0

- Fix Camera Access for Linux (Snap and Flatpak)

## 0.21.22.0

- Fix Camera Access on MacOS
- Package Advanced runtime Libraries

## 0.21.21.0

- Make native dependency resolve for plugins more robust (fixes a possible issue on MacOS)
- Fix Output View sometimes showing wrong line colors
- Adjust URL open protocol as start option
- Add possibility to reset settings to default value

## 0.21.20.0

- Fix Regex VHDL Node Extractor parsing comments
- Fix OSSCadSuite Environment Variable (which caused NextPNR to not work properly)
- Implement Functionality to open OneWare from browser links oneware://...
  
## 0.21.19.0

- Revert PackageStatus change leading to incompatible Hardware Support Packages in OneAI Extension
  
## 0.21.18.0

- Fix upgrading to prerelease
- Add MacOS Code Signing

## 0.21.17.0

- Fix Opacity for Watermarks
- Add PackageWindowService
- Upgrade to .NET 10
- Fix folder deletion crash
- Simplify feedback form

## 0.21.16.0

- Add possibility to switch between node selectors
- Add autolaunch action for plugins
- Change compatibility requirment to first two digits of a version
- Add PCF File selection for Yosys
- Rename "New Project" to "New FPGA Project" for .fpgaproj format
  
## 0.21.15.0

- Fix Visual Issue in Project Explorer
- Fix Save and Compile not working in Pin Planner
- Keep files open on Project Reload
- Fix inconsistent Dropdown menu sizes in Package Manager Version selector
- Fix possible infinite loop when parsing port declaration using the Regex Method
- Fixed infinite loop (only occurred when typing ' IS  ' after adding line-break)
- [Windows] Improved startup time after first install using advanced code sining (because of windows defender)
- Fix updating logic when trying to update from prerelease version to stable

## 0.21.14.0

- Fix menu bar not always showing completely
- Add possibility to add prerelease packages/plugins
- Add environment variable and start argument to chose different path for default project folder

## 0.21.13.0

- Welcome Screen rework
  
## 0.21.12.0

- Improve Project Explorer Performance
- Fix Library Manager
- Add Feedback Dialog

## 0.21.11.0

- Fix critical error that would disable editor features

## 0.21.10.0

- Add Setting to increase character limit before disabling features for performance reasons

## 0.21.9.0
- fixed that 'CurrentDocument' is sometimes null after init
- Added a flyout next to the settings to display account information
- Add OssCadSuite Release 27.08.2025

## 0.21.8.0
- Update Packages
- Fix Window Closing Events

## 0.21.7.0

- Fix Slider Setting Validation
- Fix making space for hidden settings
- Update Splashscreen
- Add Commandline options helper
- Add new styles

## 0.21.6.0

- Fix VCD Viewer Bit parsing (thx to timonix)
- Prevent windows from being larger than the screen
- Cloud related changes, OneWare Studio no longer requires Git to use OneWare Cloud
  
## 0.21.5.0

- Fix window scaling issues

## 0.21.3.0

- Update Packages and Language Support
- Extended Connectivity with OneWare Cloud
- Small fixes and adjustments

## 0.21.2.0

- Allow plugins to load additional plugins
- Add project settings functionality

## 0.21.1.0

- Improve VCD Live View
- Switch RX and TX in USB Component
- Add VHDL Standard to Project Properties
- Fix a pissuble VCD Viewer crash when zooming in
- Make VCD Viewer Signals Selectable (needed for Extensions)
- Small bug fixes

## 0.21.0.0

- Upgrade to NET9
- New Plugin Compatibility System
- Various fixes and improvements
  
## 0.20.5.0

- Allow clicking on error messages (from GHDL) with control to jump to file
- Allow adding custom sources for Packages
- Add Library Explorer (needed for future updates)
- Add new GUI Element for FPGAs (pinBlock)

## 0.20.4.0

- Fix GTKWave not working from oss-cad-suite on Windows
- Fix one bug with indentation in VHDL
- Add "event" type to VCD Viewer

## 0.20.3.0

**There might be some issues on Windows after this update, caused by the installer. To resolve them, simply remove and re-install!**

- Fix VCD not showing small changes
- Fix VCD showing changes when value doesn't change
- Update VHDL support
- Fix some smaller issues
  
## 0.20.1.0

- Add more elements for FPGA GUI Creation
- Fix FPGA GUI for fractional scaling
  
## 0.20.0.0

**This update changes the way FPGA Dev Boards are loaded. As of now (9th August), only Max1000 and IceBreaker are available as packages, the others will follow in the coming days!**

- Add System that allows adding any FPGA Board by using JSON Files (with GUI!). **Documentation will follow**
- You can now zoom and move around with rightclick (or WASD/Arrow keys) in the Connect and Compile window!
- Add search combo box to some GUIs
- Fix some package incompatibility issues for future versions.
- Fix issue that caused the langauge server options not to be visible
- Fix SearchBox reset button

## 0.19.2.0

- Fix saving for custom device properties (Yosys/Quartus/...)
- Improve VCD Scale
- Improve Completion filtering
- Change Releases to Github Releases

## 0.19.1.0

- Fix Comboboxsetting binding error

## 0.19.0.0

**Due to changes with the plugin system, some plugins might need to be removed and reinstalled afer installing this update!**

- Update Plugin Base
- Delete files using the delete key
- Lots of small fixes and improvements (Avalonia Update)

## 0.18.5.0

- Fix terminal size on macos
- Ignore VT_VERSION Environment for terminal
- Improve scrolling in terminal
- Fix crash for linux terminals

## 0.18.4.0

- Fix possible terminal crash
- Change default terminal on MacOS zo zsh (if available)
- Open .GHW and .FST with GTKWave by default, if it is available
- Extensions will no longer lose their settings if they are incompatible because of IDE update

## 0.18.3.0

- Update base packages
- Add automatic package updates to IDE Updater system
- Fix snippets for some c++ completions
- Fix "update successful" notification showing every start

## 0.18.2.0

- Add snippet support for completion
- Added snippets for VHDL and Verilog completion
- Fix changelog not loading after update
- Fix completion getting out of sync with LSP

## 0.18.1.0

- Fix two possible crashes caused by invalid highlighting due to out of sync LS with editor
- Remove round bottom corners for main window in Windows 11

## 0.18.0.0

- VCD ignore entries without value change
  
## 0.17.7.0

**There was a bug with the builtin updater, make sure to manually download this update**

- Fix IDE Updater download path
- Fix VCD Viewer for files with large amount of signals
- Fix VCD Viewer vertical scrolling
- Add VCD Viewer horizontal scrolling with Mousewheel + Shift
- Added LSP Document Highlighting functionality
- Added LSP Inlay Hints functionality
- Added LSP support for semantic token highlighting
- Hide external errors on default (changeable in experimental settings)
- Improve control and click action for LSP (was broken on MacOS)
- Added binaries for linux, if snap is not available

## 0.17.6.0

- Update VHDL / Verible support
- Remove TOML Creator
- Fix FixedPointShift for negative Signed Integers in VCD
- Escape string produces by ASCII VCD lines
  
## 0.17.5.0

- Fix Signed Decimal Converter for VCD
- Fix Hex Converter for VCD
- Add ASCII Converter for VCD
- Add IDE Updater for Windows/MacOS

## 0.17.4.0

- Add VCD Viewer Horizontal Scrollbar
- Fix an issue where errors in child processes (GHDL, ...) would get ignored
  
## 0.17.3.0

- Hide Hover box when focus lost
- VCD Viewer now correctly shows all STD_LOGIC values in binary mode
- Improved VCD Rendering
- Improved VCD Parsing with multiple threads
  
## 0.17.2.0

- Hide Hover box when alt tabbing
- Update linux libraries

## 0.17.1.0

- Fix small version upgrades on windows
- Update OneWare.Essentials Plugin base to 0.5.0
- Update OneWare.UniversalFPGAProject Plugin base to 0.20.0
- Fix auto bracket
- Fix Completionwindow tooltip misplacement
  
## 0.17.0.4

- Fix open project dialog on Unix
- Allow selecting completion items by click
  
## 0.17.0.3

- Fix VCD Viewer error when loading small VCD Files with multiple threads
- Add VCD Viewer Datatypes
- Add Fixed Point Shift
  
## 0.17.0.2

- Add VCD Viewer support for REAL Type
- Fix VCD Viewer invalid value casting
- Adjust VCD Viewer styles
- Fix an VCD Viewer issue that hides small changes in a big timewindow
  
## 0.17.0.1

- Fix binary packages not setting environment variables at all times
- Add Max1000 16k, Max10 Ultra and Cyc5000
- Add more options to customize programming workflows
- No longer remove empty folders while renaming them

## 0.16.8.0

- Add Max10 and Max1000 to default FPGA list
- Add Long Term Programming
- Add device-conf for each device, allowing to customize Toolchain/Loader arguments
- Add button for VCD Viewer to add signals
- Minor Style changes

## 0.16.6.0

- Improve Package Manager System, allowing to directly update binaries such as GHDL
- Add VHDL-LS Package for OSX-ARM64
- Fix an issue with VCD Viewer reloading files after showing live simulation

## 0.16.4.0

- Fix Internal environment settings
- Fix VCD Parser not correctly showing values on all scopes

## 0.16.2.0

- Fix wrong VCD Path after Simulation
  
## 0.16.1.0

- Add Testbenches to Project System for easy GHDL/IVerilog settings
- Add Update Notifications for future versions
- Force child processes to close with studio
- Make VCDViewer correctly use $timescale in VCD Files
- Make VCDViewer controllable by keys (arrow keys for navigation and CTRL+Wheel for zoom)
- Make VCDViewer focus on set marker while zooming
- API Changes for easier plugin development

## 0.15.3.0

- Yosys/OpenFPGALoader fixes
- Added timer to tasks
- Bug fixes

## 0.15.0.0

- Lots of bug fixes
- Add Max10 Board
  
## 0.14.0.0

- Lots of bug fixes
  
## 0.13.1.0

- First Preview Release
