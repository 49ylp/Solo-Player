# Solo Player

Lightweight, portable Windows media player built on **mpv** and **uosc** with a dark glassmorphism UI, multi-track audio mixer, and built-in video editor.

---

## Features

- **Dark Glassmorphism UI**: Borderless minimal interface, cursor-anchored menus, and customizable control bar buttons (`Show / Hide Buttons`).
- **Multi-Track Audio Mixer**: Listen to and adjust multiple audio tracks simultaneously with persistent volume/track memory.
- **Configurable Seek & Frame Stepping**: Jump 5s–60s (right-click to switch duration) and step forward/backward frame-by-frame.
- **Built-In Video & Multi-Track Editor (`Alt + E`)**:
  - Trim start/end and cut multiple middle segments with live skip preview.
  - Global and partial speed zones (`0.25x`–`4.0x`).
  - Add Arabic/English/Emoji text, resizable images, blur boxes, crop (`16:9`, `9:16`, `1:1`, `4:3`), rotation, and color/fade adjustments.
  - Export to `MP4`, `MKV`, `MOV`, `WebM`, `GIF`, `MP3`, or `M4A`.
  - Full **Video Bitrate / CRF / Target Size (MB)** and **Audio Bitrate / Codec** controls.
  - Preserves all audio tracks and their exact names on export.
- **Video Rotator**: 4-step 90° clockwise rotation (`r`), right-click or `Alt + R` to reset.
- **Single Instance**: Opening a new file replaces playback in the active player window instead of opening multiple windows.
- **GitHub Auto-Updater**: In-player update checker with automatic or manual installation directly from GitHub.
- **Playback Tools**: Picture-in-Picture (`P`), Sleep Timer (`Alt + T`), Loop Cycle (`l`), Speed Slider (`0.5x`–`2.0x`), Instant Replay, Click-to-Toggle Timer, and Hover Thumbnails.

---

## Download & Installation

- **Windows Installer**: Download `Solo-Player-Setup.exe` from [Releases](https://github.com/49ylp/Solo-Player/releases/latest).
- **Portable ZIP**: Download `Solo-Player-v1.0.0-windows-x64.zip` from [Releases](https://github.com/49ylp/Solo-Player/releases/latest), extract, and run `SoloPlayer.exe`.

---

## Shortcuts

| Key / Mouse | Action |
| :--- | :--- |
| `Left Click` / `Space` / `p` | Play / Pause (or replay at end) |
| `Double Click` / `f` | Toggle Fullscreen |
| `Right Click` | Context menu |
| `Left` / `Right` | Seek by active step (default 5s) |
| `.` / `,` | Next / Previous frame |
| `Up` / `Down` / `Wheel` | Volume up / down |
| `m` / `Alt + A` | Audio Mixer |
| `Alt + E` | Open Video Editor |
| `P` / `Alt + P` | Picture-in-Picture |
| `Alt + T` | Sleep Timer |
| `l` | Cycle loop mode |
| `r` / `Alt + R` | Rotate 90° / Reset rotation |
| `[` / `]` / `Backspace` | Speed down / up / reset |
| `q` / `Q` | Quit / Quit & save position |

---

## License

MIT License. Embedded components retain their respective open-source licenses (`mpv`, `uosc`, `thumbfast`, `FFmpeg`, `Inter`).
