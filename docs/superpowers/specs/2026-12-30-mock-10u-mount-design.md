# Mock 10u mount for 1000-point model testing

Date: 2026-12-30

## Intent

George is working with the 10 Micron team to find out what happens in the
plugin when a model is built with 1000 points instead of today's maximum of
100. No hardware that accepts 1000 points is available, so the plugin needs a
stand-in mount that reports itself as a "10micron AZ2500DDS" and accepts up to
a configurable number of alignment points.

Success: George picks "10u Mock Mount" in NINA's telescope dropdown, connects,
generates 1000 points in the 10u Model Builder, runs a build to completion in
minutes, and sees the resulting 1000-star model in the 10u Model pane. Anything
in the plugin that breaks or crawls along the way is the finding.

## Goals

- A "10u Mock Mount" entry in NINA's telescope chooser, usable like any other
  telescope.
- The plugin treats it as a supported 10u mount with no special-casing in the
  command/parsing path: raw 10u commands go out as text, replies come back as
  text in the mount's real format, and the existing parsers handle them.
- Three settings: model name (default `AZ2500DDS`), firmware version, maximum
  model points (default 1000).
- "10micron AZ2500DDS" is a supported product for real mounts too.
- The 100-point limit becomes a per-connected-mount value.
- When the mock is connected, the model builder can skip the exposure and
  plate solve and fabricate a solve result, and the mock can jump to each
  target instead of slewing. Each is a setting, so a run can be fast (minutes)
  or realistic.
- The mock is opt-in: an "Enable mock mount" plugin option, off by default,
  controls whether the dropdown entry exists at all.

## Non-goals

- Real pointing-model maths. Fit results (RMS, polar error, per-star error) are
  invented, plausible-looking numbers.
- Any 10u protocol change for >100 points. Same commands, wider numbers. If
  10 Micron specifies changes, that is follow-up work.
- Raising the limit for real mounts. Every real mount, including a real
  AZ2500DDS, stays at 100.
- Persisting the mock's alignment or saved models across NINA restarts.
- Changes to TestApp.

## Anti-goals

- The mock must not disturb settings saved for the real mount. Today a
  successful 10u connect writes `Options.DriverID`, `IPAddress` and
  `MACAddress`, which the Power On (wake-on-LAN) feature relies on. Connecting
  the mock must leave all three untouched.
- Real-mount behaviour must not change. No new command is ever sent to a real
  mount, and the 100 limit still applies to it everywhere.
- Mock code must not be reachable by accident: the shortcuts and the raised
  limit apply only while the mock device is the connected telescope, and
  ordinary users never see the mock unless they tick the opt-in option.

## Constraints

- NINA.Plugin 3.2.0.9001, net8.0-windows. `NINA.Equipment` exposes
  `IEquipmentProvider<T>`, the hook plugins use to add devices to a chooser.
- The plugin reaches the mount only through
  `ITelescopeMediator.SendCommandString/Bool/Blind` (see
  `TelescopeMediatorMountCommander`), which call the connected `ITelescope`.
- `ASCOM.Simulator.Telescope` is registered on George's machine and is the
  simulator to wrap.
- Unit tests live in `NINA.Joko.Plugin.TenMicron.Tests` (NUnit, Moq,
  FluentAssertions).

## Approaches

**A. Mock telescope device answering 10u commands as text (chosen).** A plugin
provided `ITelescope` appears in NINA's chooser. It delegates motion and
position to the ASCOM simulator and answers raw 10u commands from an in-memory
emulator. Everything above the telescope mediator runs unchanged, parsers
included. Most code: a pass-through telescope wrapper plus the emulator.

**B. Toggle in plugin options, same text emulator.** The user connects the
ASCOM simulator directly and a plugin option swaps in a command interceptor.
Same parser coverage, no wrapper. Not a connection target, and easy to leave
on by mistake.

**C. Fake `IMount`.** Returns ready-made objects above the parsing layer.
Least work, but skips the response parsers, which are a likely breaking point
at 1000 points.

George chose A: it is the most faithful, and it is the only one that is a
real connection target.

## Design

### 1. Mock telescope device

- A MEF-exported `IEquipmentProvider<ITelescope>` returns one device when
  "Enable mock mount" is ticked, and none otherwise. Ticking it takes effect
  the next time NINA rescans telescopes. Display name "10u Mock Mount"; id `TenMicron.MockMount` (not an ASCOM ProgID,
  so `MountUtility.GetMountAscomConfig` returns null for it and ASCOM config
  validation is skipped, as it already is for non-ASCOM ids).
- The device wraps NINA's own ASCOM telescope class instantiated for
  `ASCOM.Simulator.Telescope` and forwards every `ITelescope` member to it,
  except identity members and the three raw-command methods, which go to the
  emulator.
- Slew mode setting, "Instant" (default) or "Simulator". In Instant mode a
  slew request moves the simulator straight to the target without a timed
  slew (for example by syncing it there) and reports success immediately. In
  Simulator mode slews are forwarded and take as long as the simulator takes.
- If the simulator is not installed, connecting fails with a clear message
  naming the missing driver.
- Mock settings are read when the device connects; changing them takes effect
  on reconnect.

### 2. 10u command emulator

A plain class with no NINA UI dependencies: takes a command string, returns the
reply string. It needs only a small interface onto the simulator (RA, Dec,
sidereal time, side of pier, UTC, tracking/slewing/parked state, set tracking)
so it can be unit-tested with a fake.

It covers every command `Mount.cs` sends:

| Commands | Behaviour |
|---|---|
| `:GVP#` | `10micron <model name>#` |
| `:GVN#`, `:GVD#`, `:GVT#` | configured firmware version; fixed build date and time |
| `:GETID#`, `:GIP#`, `:GMAC#` | fixed fake values in the real formats |
| `:GR#`, `:GD#`, `:GS#`, `:pS#`, `:GUDT#` | from the simulator, JNow, formatted as the mount does in ultra-precision mode |
| `:Gstat#` | derived from simulator state (tracking, stopped, slewing, parked) |
| `:TQ#`, `:TL#`, `:TSOLAR#`, `:AP#`, `:AL#`, `:GT#` | start/stop tracking on the simulator; rate remembered and reported |
| `:Glms#`/`:Slms`, `:Gstm#`/`:Sstm`, `:Guaf#`/`:Suaf`, `:GREF#`/`:SREF`, `:GRPRS#`/`:SRPRS`, `:GRTMP#`/`:SRTMP`, `:Gdat#`/`:Sdat` | held in memory; setters succeed and getters return what was set |
| `:newalig#` | starts a new alignment spec; `V#` |
| `:newalpt…#` | appends the point, returns the new count; `E#` once the configured maximum is reached or no spec is open |
| `:endalig#` | with 3 or more points, the spec becomes the active alignment; `V#`. Otherwise `E#` |
| `:getalst#`, `:getaliN#` | star count and per-star info of the active alignment |
| `:getain#` | invented fit summary; RMS derived from the per-star errors |
| `:delalig#`, `:delalstN#` | clear the alignment / remove one star |
| `:modelcnt#`, `:modelnamN#`, `:modelsv0…#`, `:modelld0…#`, `:modeldel0…#` | in-memory named copies of the alignment |
| `:U2#`, `:EMUAP#:U#` | accepted, ignored |
| `:shutdown#` | logged, reports success, does nothing else |

Per-star error is the angular separation between the mount and solved
coordinates sent in `:newalpt`, so the model pane's error chart reflects the
fabricated offsets.

An unrecognised command is logged as an error with its text and fails the same
way a failed command does today, so gaps in the emulator are visible, not
silent.

### 3. Supported product

Add `10micron AZ2500DDS` to `MountUtility.SupportedProducts`. A mock model name
that is not on the list is rejected exactly as a real unsupported mount would
be.

### 4. Per-mount point limit

- `MountInfo` gains `MaxModelPoints` and `IsMock`.
- On connect, `MountVM` sets them: mock device id → the configured mock
  maximum and `IsMock = true`; anything else → 100 and `false`. The limit is
  decided from the connected device's id, never by asking the mount.
- `ModelPointGenerator` enforces the connected mount's limit in place of the
  `MAX_POINTS` constant (100 when nothing is connected), and its candidate cap
  scales with the limit.
- The golden-spiral count setter and the three XAML range checks that
  hard-code 100 follow the same limit.
- For the mock, `MountVM` skips writing `DriverID`, `IPAddress` and
  `MACAddress`.

### 5. Mock solve shortcut

Exposure mode setting, "Instant" (default) or "Actual". In Actual mode the
builder behaves exactly as it does for a real mount: it exposes with whatever
camera is connected and plate solves the image. In Instant mode, in
`ModelBuilder`, when the connected mount is the mock:

- The mount-reported values are read as today (pier side, RA, Dec, UTC,
  sidereal time).
- No exposure is taken and no solver runs. The "solved" position is the
  mount-reported JNow position plus a small random offset (about 30 arcseconds
  typical, independent in RA and Dec).
- The point then goes through the existing add-to-alignment path unchanged.
- A connected camera is not required for an Instant-mode mock build.

The exposure mode is read at the start of each build.

### 6. Settings

A "Mock mount" section on the plugin options page, stored through the existing
options accessor:

- Enable mock mount (checkbox, default off). The remaining settings are shown
  only when it is ticked.
- Model name (default `AZ2500DDS`)
- Firmware version
- Maximum model points (default 1000, at least 3)
- Slew mode: Instant (default) / Simulator
- Exposure mode: Instant (default) / Actual

## Testing

- Emulator, driven through the real `Mount` class and parsers: product and
  firmware round-trip; a full `newalig` → 1000 × `newalpt` → `endalig` cycle;
  reading back all 1000 stars; rejection of point 1001; model save/load/delete.
- Generator: honours a 1000 limit, still rejects above the limit, still 100 by
  default.
- Builder: with a mock mount in Instant exposure mode, no capture or solve call
  is made and points are added to the alignment; in Actual mode the normal
  capture and solve calls are made.
- Device: Instant slew mode does not issue a timed slew; Simulator mode
  forwards it. The provider returns no device when the opt-in is off.
- `MountVM`/utility: AZ2500DDS supported; mock connect leaves `DriverID`,
  `IPAddress`, `MACAddress` unchanged.
- The end-to-end 1000-point run inside NINA is George's manual test; it is the
  purpose of the work and its findings are out of scope here.

## Left to the builder

- How to construct NINA's ASCOM telescope class for the simulator and the
  mechanics of forwarding the `ITelescope` surface.
- How the fixed reply formats (`:GIP#`, `:GUDT#`, coordinates) are produced, as
  long as the existing parsers accept them.
- How the XAML range checks become limit-aware (the stock range rule takes a
  constant).
- Converting the simulator's reported coordinates to JNow if it reports J2000.
- The mechanism for an instant jump on the simulator.
- Default firmware version string and the invented fit numbers.
- Class and file names, following the existing folder layout.
