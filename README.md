# Solo Player

Solo Player is a modern, lightweight, and portable media player for Windows powered by **mpv** and enhanced with dark glassmorphism interface (**uosc**). Designed for creators, editors, gamers, and media enthusiasts who demand seamless multi-track audio control, minimalist aesthetics, and responsive playback performance.

---

## Key Features

### Modern Dark Glassmorphism UI
- **Flat Glass Aesthetic**: Translucent dark layers, subtle borders, rounded corners, and crisp typography using the **Inter** font family.
- **Borderless & Minimal**: Clean frame without default window borders, with auto-hiding top bar and timeline controls.
- **Cursor-Anchored Context Menus**: Right-clicking opens the menu directly at your mouse pointer (like VLC), while the bottom-left menu button anchors neatly to the bottom-left corner without covering the screen.
- **Zero Distraction**: No dark background dimming curtain when opening menus, keeping your video clear and unobscured.

### Real-Time Multi-Track Audio Mixer
- **Simultaneous Multi-Track Playback**: Toggle and hear multiple audio tracks at the same time in real-time.
- **Zero-Stutter Routing**: Seamless dynamic FFmpeg `lavfi-complex` filtering (`volume` and `amix`) that adapts immediately without stuttering or re-buffering.
- **Dedicated Mixer Popover**: Click the audio mixer button on the control bar or press `m` / `Alt+a` to open a dedicated slider panel with per-track checkboxes, real-time volume faders (0% to 100%), and a single-click reset button.
- **Real Track Names**: Automatically extracts actual track titles and recording metadata (e.g., from OBS multi-track recordings like *Game*, *Discord*, *Mic*, *Desktop*) rather than generic track numbers.
- **Persistent Memory**: Automatically preserves track selections and individual volume levels across video repeats, playlist navigation, and when opening new clips.

### YouTube-Style Playback & Interactive Timer
- **Intuitive Time Display**: Current elapsed time on the left, total duration on the right.
- **Click-to-Toggle Time Format**: Click either the beginning or ending timestamp to instantly toggle between **Fixed Time** (total length, e.g., `10:45`) and **Countdown Time** (remaining time, e.g., `-08:15`).
- **Instant Replay at End**: Clicking anywhere on screen or pressing space/play when a video reaches the end instantly rewinds to `00:00` and resumes playback.
- **Play/Pause Fade Animation**: Clicking the center of the video triggers a smooth visual play/pause indicator with fade out.

### Customizable Control Bar
- **Show / Hide Buttons**: An in-menu toggle panel (**Show / Hide Buttons**) allows you to customize the bottom bar live—easily hide buttons you don't need (Subtitles, Sleep Timer, Playlist, Volume, etc.) and save preferences automatically.
- **Compact Horizontal Volume**: An unobtrusive horizontal volume slider nestled directly inside the bottom-right control bar with double-click reset to 100% and mute toggle.

### Built-In Productivity Tools
- **Picture-in-Picture (PiP)**: Press `P` or click the PiP button to instantly scale the window to 20% screen size, pin it borderless in the bottom-right corner, and set it always-on-top.
- **Sleep Timer**: Select predefined countdown intervals (15m, 30m, 45m, 1h, 2h) with a live remaining badge on the control bar and auto-exit when complete.
- **Loop Cycle**: Single button and hotkey (`l`) to cycle through **Off** → **Loop Playlist** → **Loop Current Video (1)**.
- **Playback Speed Control**: Smooth slider for speeds from 0.5x to 2.0x, with double-click to instantly reset back to normal 1.0x speed.
- **Fast Hover Thumbnails**: Powered by `thumbfast` for instant seek-bar video frame previews.

---

## Requirements

- **Operating System**: Windows 10 or Windows 11 (64-bit).
- **Graphics**: GPU supporting DirectX 11 / Direct3D 11 (`d3d11` backend with `gpu-next`).

---

## Download & Installation

Choose your preferred way to get Solo Player:

### Option 1: Windows Installer EXE (Recommended)
1. Download **`Solo-Player-Setup.exe`** directly from the [Latest Releases](https://github.com/49ylp/Solo-Player/releases/latest).
2. Run the installer wizard.
3. It sets up Start Menu & Desktop shortcuts, registers media file associations (.mp4, .mkv, .avi, etc.), adds "Play with Solo Player" to your right-click context menu, and includes a full uninstaller in Windows Settings.

### Option 2: Standalone Portable ZIP (No Install Required)
1. Download **`Solo-Player-v1.0.0-windows-x64.zip`** from [Latest Releases](https://github.com/49ylp/Solo-Player/releases/latest).
2. Extract the archive anywhere on your drive or USB stick.
3. Launch **`mpv.exe`** directly—fully self-contained with all scripts, fonts, and dark theme pre-configured.

### Option 3: Automatic Setup from Source
1. Clone or download this repository.
2. Run **`updater.bat`** in the root directory to fetch the official 64-bit runtime binaries.
3. Launch **`mpv.exe`**.

### Option 3: Manual Binary Download
1. Download the latest Windows `mpv` 64-bit portable build from the [mpv-winbuild-cmake releases](https://github.com/shinchiro/mpv-winbuild-cmake/releases) (or [mpv.io](https://mpv.io)).
2. Extract `mpv.exe`, `mpv.com`, and `d3dcompiler_43.dll` into the root directory of this repository (alongside the `portable_config` folder).
3. Ensure the folder structure matches:
   ```text
   Solo Player/
   ├── mpv.exe
   ├── mpv.com
   ├── d3dcompiler_43.dll
   ├── updater.bat
   ├── installer/
   └── portable_config/
       ├── mpv.conf
       ├── input.conf
       ├── fonts/
       ├── scripts/
       └── script-opts/
   ```
4. Double-click **`mpv.exe`** or drag-and-drop any video/audio file onto it.

---

## Keyboard & Mouse Shortcuts

| Key / Mouse | Action |
| :--- | :--- |
| `Left Click` | Play / Pause (or replay from start if video ended) |
| `Double Left Click` | Toggle Fullscreen |
| `Right Click` | Context menu (anchored directly at mouse cursor) |
| `Space` / `p` | Play / Pause |
| `f` / `Esc` | Enter / Exit Fullscreen |
| `Left` / `Right` | Seek backward / forward 5 seconds |
| `Shift + Left` / `Shift + Right` | Seek backward / forward 30 seconds |
| `Up` / `Down` | Volume up / down 5% |
| `Wheel Up` / `Wheel Down` | Volume up / down 2% |
| `m` / `Alt + a` | Toggle Audio Mixer popover drawer |
| `P` / `Alt + p` | Toggle Picture-in-Picture mode |
| `Alt + t` | Open Sleep Timer menu |
| `l` | Cycle Loop mode (Off → Playlist → File) |
| `[` / `]` | Playback speed down / up by 0.1x |
| `Backspace` | Reset playback speed to 1.0x |
| `q` | Quit |
| `Q` | Quit and save position for resume |

---

## Folder Structure

```text
Solo Player/
├── portable_config/
│   ├── mpv.conf                  # Core video output, gpu-next, and rendering profiles
│   ├── input.conf                # Mouse mappings, shortcut keys, and uosc menu tree
│   ├── fonts/                    # Inter font family & custom icon glyphs
│   ├── scripts/
│   │   ├── uosc/                 # uosc GUI engine and custom elements
│   │   ├── audio_mixer.lua       # Multi-track audio routing and persistence
│   │   ├── pip_toggle.lua        # Picture-in-Picture window management
│   │   ├── sleep_timer.lua       # Sleep timer countdown and auto-quit
│   │   ├── loop_cycle.lua        # Unified playlist / file loop toggle
│   │   └── thumbfast.lua         # Video thumbnail caching and preview generator
│   └── script-opts/
│       ├── uosc.conf             # Glassmorphism theme, layout, and control buttons
│       └── thumbfast.conf        # Thumbnail preview resolution and engine
├── updater.bat                   # One-click updater for portable mpv binaries
└── README.md
```

---

## License

This configuration and its custom scripts are provided under the MIT License. Embedded components and dependencies retain their respective open-source licenses:
- [mpv](https://mpv.io) — GPLv2+ / LGPLv2.1+
- [uosc](https://github.com/tomasklaen/uosc) — LGPLv2.1
- [thumbfast](https://github.com/po5/thumbfast) — MIT
- [Inter Font](https://rsms.me/inter/) — SIL Open Font License 1.1
