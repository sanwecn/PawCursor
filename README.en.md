# PawCursor 🐾

[简体中文](README.md) · **English**

A pure C# desktop kitten for Windows. Completely offline, transparent, click-through, single-file executable with zero external runtime dependencies. Your kitten chases your cursor, winds up and swats clicks with its paws, bats a yarn ball while you drag, and curls up for a nap when you pause.

**[Download Windows x64 (v1.2.0)](https://github.com/miniongk/PawCursor/releases/latest/download/PawCursor-win-x64.zip)** · [Releases](https://github.com/miniongk/PawCursor/releases) · [MIT License](LICENSE)

![Live animated kitten chasing, swatting, playing with yarn, napping, and Siamese showcase](docs/actions.gif)

![Seven coats: Black Cat, Orange Tabby, White with Grey Heart, Calico, Silver Tabby, Mackerel Tabby, and Siamese](docs/coats.png)

## Highlights

- **Pure C# Real-Time 3D Rendering**: Articulated 3D joint projection, soft-blended silhouette, and velvet top-light shading — no WebView2 or third-party runtimes required, with native multi-monitor & per-monitor DPI support.
- **7 Distinct Coats**: Black Cat, Orange Tabby, White · Grey Heart, Calico, Silver Tabby, Mackerel Tabby, and Siamese. All markings are evaluated directly on the 3D surface so they never bleed through or detach while turning, rolling, or raising paws.
- **Expressive Motion & Comic Effects**: Spring-driven ear physics, squash-and-stretch paw swats, sparkling eyes, rosy blush, natural blinking, angle-aware 3D toe beans, impact rays, `MEOW!` bubbles, floating `Zzz`s, hearts, dizzy stars, and a forehead loading spinner.
- **Multi-Tier Autonomous Chasing & Run-Up Pounce**: Instead of rigid cursor tethering, your kitten adapts naturally by distance and pace — strolling calmly nearby, sprinting energetically across medium/far distances, and when the pointer moves far away, taking a running approach before probabilistically pausing into a **hunter crouch → hind-leg push-off → parabolic ballistic pounce → front-paw cushioned landing** right beside your cursor.
- **Natural Idle Life & Easter Eggs**: Keeps its natural arrival heading when you stop (no robotic spin), then unhurriedly sits before napping — occasionally surprising you with **face washing**, **kneading**, a **curious paw poke at your cursor**, or two secret Easter eggs (**hind-leg ear scratch + head shake**, and **standing up to bat at an invisible floating butterfly**).
- **Interactive Gestures & Previews**: Real-time multi-tier chasing, run-up pounce, idle Easter eggs, and 16 reactive actions, plus **Wash Face**, **Knead**, **Pounce Leap**, and **3 Swats** previews right inside PawCursor Studio.
- **PawCursor Studio Control Panel**: No more clunky taskbar right-click menus! Press **`Alt + P`** (or `Alt + Middle-Click`, or click the tray cat icon) to open a frameless rounded control window featuring a **live 60fps 3D interactive kitten stage** on the left and clean tabbed controls on the right (7 coats + Surprise Me, size, 12 action previews, volume, yarn ball toggle, and 5 languages), adapting automatically to Windows Light/Dark themes.
- **Hide from Screenshots & Screen Recording**: Uses native Windows `WDA_EXCLUDEFROMCAPTURE` so your kitten stays visible on your monitor while staying completely invisible in screenshots, recordings, and screen shares (enabled by default; toggleable anytime in PawCursor Studio).
- **Built-in 5 Languages**: Supports **简体中文, 繁體中文, English, 日本語, 한국어** — auto-detects your Windows UI language on first launch and switches live inside the Studio panel without restarting.

## Getting Started

Requires Windows 10 / 11 x64 (uses built-in .NET Framework 4.8). Extract the ZIP and double-click `PawCursor.exe` — no administrator privileges needed.

Press **`Alt + P`** anytime (or `Alt + Middle-Click`, or click the tray cat icon) to open or hide **PawCursor Studio**. Closing the window (`×` or `Esc`) only hides the panel while your kitten stays active on the desktop; click **Quit PawCursor** (or double-click the tray icon) to exit completely.

| Input | Kitten Reaction |
| --- | --- |
| Move mouse | Calm walk nearby, brisk sprint at medium/far range with anti-slip footwork |
| Move mouse very far away | Sprints into striking range, then probabilistically crouches & pounces onto the cursor |
| Pause mouse | Keeps natural heading → sits (occasional wash / knead / poke / ear-scratch / butterfly-bat Easter eggs) → curls up & sleeps (`Zzz`) |
| Left / Right / Middle click | Wind up left, right, or both paws and arc-swat onto cursor with sound & impact rays |
| Left-drag | Crouch and playfully bat a rolling pink yarn ball |
| Scroll wheel | Tuck and somersault roll |
| Volume keys | Meow aloud with a `MEOW!` speech bubble |
| Gentle / Fast shake | Happy 360° spin with hearts / Dizzy tumble with orbiting stars |
| Windows busy cursor | Forehead loading spinner |
| Move again after nap | Stretches and wakes up with a yawn |

## Audio & Privacy

Default volume is 35% and can be muted anytime. PawCursor only listens to local cursor movement, wheel, volume keys, and cursor state. Everything is rendered and played locally with zero telemetry, zero file reads, zero network requests, and no changes to system cursors or startup items.

Preferences are saved in `%LOCALAPPDATA%\PawCursor\settings.txt`.

## Building & Testing Locally

Run from 64-bit Windows PowerShell in the repository root using the built-in 64-bit .NET Framework C# compiler:

```powershell
.\build.ps1 -Test
.\bin\PawCursor.exe
```

The automated test renders 680 deterministic frames in a hidden window and verifies all 7 coats, 16 core actions, timed left/right/both paw impacts, yarn dragging, queued meow, 11 audio cues, and all 5 UI locales silently. Set `PAWCURSOR_TEST_FRAMES` to an existing empty directory to export every frame as PNG.

## Project Layout & License

- [Desktop.cs](src/Desktop.cs), [StudioWindow.cs](src/StudioWindow.cs) & [Locale.cs](src/Locale.cs): Layered transparent window, multi-monitor DPI, PawCursor Studio control panel with live 3D stage, 5-language localization, and deterministic test runner; [Effects.cs](src/Effects.cs): local PCM audio playback.
- [Posture.cs](src/Posture.cs), [Cat.cs](src/Cat.cs), [Surface.cs](src/Surface.cs), [Fur.cs](src/Fur.cs), [Accents.cs](src/Accents.cs): 3D projection, soft-blended velvet shading, 7 coats, toe beans, and comic accents.
- [Movement.cs](src/Movement.cs), [Gestures.cs](src/Gestures.cs), [Pursuit.cs](src/Pursuit.cs), [Footwork.cs](src/Footwork.cs), [Kitten.cs](src/Kitten.cs), [Renderer.cs](src/Renderer.cs): Path steering, anti-slip footwork, and full animation state machine.
- Pure C# implementation released under the [MIT License](LICENSE).
