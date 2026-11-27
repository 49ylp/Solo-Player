# Solo Player

Solo Player is a modern, lightweight, and portable media player for Windows built on **mpv** with a dark glassmorphism interface (**uosc**). Designed for seamless multi-track audio control, minimalist aesthetics, and high-performance playback.

---

## Features

### Dark Glassmorphism Interface
- **Translucent Aesthetic**: Dark glass layers with clean borders and typography using the **Inter** font.
- **Borderless & Minimal**: Frameless window design with auto-hiding controls and timeline.
- **Cursor-Anchored Context Menu**: Right-click opens menus directly at the cursor location with no background dimming.

### Multi-Track Audio Mixer
- **Simultaneous Multi-Track Playback**: Listen to and balance multiple audio tracks at once.
- **Dedicated Mixer Panel**: Click the audio mixer button or press `m` / `Alt+A` to toggle tracks and adjust individual volume sliders (0%–100%).
- **Metadata Support**: Displays actual audio track names from multi-track recordings.
- **Persistent Volume & Track Memory**: Automatically preserves track selections and individual volume levels across video repeats, playlist navigation, and new clips.

### Interactive Timer & Controls
- **Configurable Seek Buttons**: Jump backward and forward by seconds. Right-click either seek button to choose jump duration: 5s, 10s, 15s, 20s, 25s, 30s, or 60s (persisted across sessions).
- **Frame-by-Frame Stepping**: Dedicated buttons to step backward or forward by a single frame.
- **Click-to-Toggle Time Format**: Click timestamps to switch between total duration (e.g., `10:45`) and countdown/remaining time (e.g., `-08:15`).
- **Instant Replay**: Clicking play when a video finishes immediately rewinds and replays from the start.
- **Single Instance**: Opening any new media file automatically switches playback in the existing player window and brings it to focus, replacing the previous clip instead of opening a new window.
- **Customizable Buttons**: Easily show or hide control bar buttons (Seek, Frame Step, Subtitles, Sleep Timer, Playlist, etc.) directly from the menu.
- **Compact Volume Slider**: Unobtrusive horizontal volume control positioned in the bottom-right corner.

### Built-In Tools
- **Video & Multi-Track Editor (`Alt + E`)**: Integrated standalone editor window launched directly from any video:
  - Trim start/end and cut out multiple middle segments with live skip preview.
  - Global speed control and partial speed zones (`0.25x`–`4.0x`).
  - Arabic/English/Emoji text overlays, resizable image overlays (`PNG`/`JPG`/`WebP`), blur/censor boxes, crop presets (`16:9`, `9:16`, `1:1`, `4:3`), rotation, and color/fade adjustments.
  - Export to `MP4`, `MKV`, `MOV`, `WebM`, `GIF`, `MP3`, or `M4A` with full **Video Bitrate / CRF / Target Size (MB)** and **Audio Bitrate / Codec** controls.
  - Preserves all selected **audio tracks and their exact track names** on export (with optional mixdown mode).
- **Picture-in-Picture (PiP)**: Instant pinned borderless mini-player (`P` or `Alt+P`).
- **Sleep Timer**: Predefined auto-exit countdown timer (`Alt+T`).
- **Loop Cycle**: Single key (`l`) to cycle through Off → Loop Playlist → Loop File.
- **Video Rotator**: Rotate video 90° clockwise in 4 steps (Right → Down → Left → Normal) or right-click to reset back to original (`r` / `Alt+R`).
- **Speed Control**: Smooth 0.5x to 2.0x playback speed slider.
- **Hover Thumbnails**: Instant seek-bar video frame previews.

---

## Download & Installation

### Option 1: Windows Installer (Recommended)
1. Download **`Solo-Player-Setup.exe`** from [Releases](https://github.com/49ylp/Solo-Player/releases/latest).
2. Run the setup wizard to install with desktop shortcut, media file associations, and context menu integration.

### Option 2: Standalone Portable ZIP
1. Download **`Solo-Player-v1.0.0-windows-x64.zip`** from [Releases](https://github.com/49ylp/Solo-Player/releases/latest).
2. Extract anywhere and launch **`SoloPlayer.exe`** or **`mpv.exe`** directly—no installation required.

---

## Shortcuts

| Key / Mouse | Action |
| :--- | :--- |
| `Left Click` | Play / Pause (or replay from start if video ended) |
| `Double Click` | Toggle Fullscreen |
| `Right Click` | Context menu at cursor |
| `Space` / `p` | Play / Pause |
| `f` / `Esc` | Fullscreen toggle / exit |
| `Left` / `Right` | Seek backward / forward by active step (default 5s) |
| `Shift + Left` / `Right` | Seek backward / forward 30s |
| `.` / `,` | Step forward / backward 1 frame |
| `Up` / `Down` | Volume up / down 5% |
| `Wheel Up` / `Down` | Volume up / down 2% |
| `m` / `Alt + A` | Audio Mixer |
| `P` / `Alt + P` | Picture-in-Picture |
| `Alt + E` | Open current clip in Video Editor |
| `Alt + T` | Sleep Timer |
| `l` | Cycle loop mode |
| `r` | Rotate video 90° clockwise |
| `Alt + R` | Reset video rotation (0°) |
| `[` / `]` | Speed down / up by 0.1x |
| `Backspace` | Reset speed to 1.0x |
| `q` | Quit |
| `Q` | Quit and save position |

---

## License

MIT License. Embedded components retain their respective open-source licenses (mpv, uosc, thumbfast, Inter).
