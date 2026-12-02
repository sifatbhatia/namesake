# Caption

*every capture deserves a caption*

A native Windows screenshot tool that names your shots after what's in them.
Inspired by [clevershot.app](https://clevershot.app/)'s smart naming, built
for Windows the way Windows apps should be built: WinUI 3, a tray resident,
no Electron, no cloud dependency, no subscription.

```
stripe-pricing.png
postfold-inbox.png
devin-exe-rebuild-email-app-imap-calendar.png
2026-12-01-notepad-shopping-list.png
```

instead of

```
Screenshot 2026-12-01 171512.png
Screenshot 2026-12-01 171523.png
Screenshot 2026-12-01 171547.png
```

## What it does

**Ctrl+Shift+2** freezes the screen. Drag an area, or click a window to grab
it whole. **Ctrl+Shift+1** takes the screen under the cursor, no questions.
Either way the shot is cropped, read, named, saved to `Pictures\Caption` and
copied to the clipboard before you've moved the mouse — and a small card
appears bottom-right with the result, in case you want to rename it, copy
the text out of it, or open the folder. Left alone, the card fades away
after nine seconds. It never steals your focus.

The name comes from what you actually captured. Drag over a browser and the
shot inherits the page; drag over a terminal and it inherits the command
line's title. Personal information — emails, API keys, card numbers, phone
numbers — is stripped from names always, no exceptions, no setting.

## How the naming works

Two tiers, both private by design.

**Local, zero-cost, always on.** The window title is parsed for its subject
(`Stripe – Pricing` becomes `stripe-pricing`); the text on screen is read
with `Windows.Media.Ocr`, which ships with Windows and runs on-device; the
process name breaks ties. Nothing is bundled, nothing leaves the machine,
nothing costs anything.

**Clever, optional, your own key.** Point Caption at your own OpenAI,
Anthropic or Gemini key and captures can be renamed semantically — the model
sees a small JPEG of the shot and suggests what it's really about. Off by
default. Keys live in the Windows Credential Vault, never in files, never
in logs. The rename happens after the save, so capture speed never depends
on a network round trip.

## The capture surface, honestly

The overlay is not XAML. It can't be: a screenshot overlay is a system
surface — fullscreen, topmost, input-hungry — and the WinUI 3 compositor
actively strips `WS_EX_TOPMOST` even after a successful `SetWindowPos`
(see microsoft/WindowsAppSDK#4801, closed not-planned). So the overlay is
what every serious Windows screenshot tool has always been: a raw Win32
window per monitor, the frozen frame staged in GDI bitmaps, dimming
pre-composited into pixels, frames double-buffered so a drag never flickers.

Everything else is WinUI 3 wearing the design language of its siblings
(PostFold's Fluent shell, Frange's calm): warm ink `#D6D3C8` on charcoal
`#121110`, hairline borders, Cascadia Mono for anything that acts like a
label, one sky-blue accent `#8DB8E8`.

## Project layout

```
Caption.App          WinUI 3 app — tray resident, the interface is hotkeys
  Capture/             freeze-frame, the Win32 overlay, window hit-testing
  Cards/               the post-capture card
  Naming/              OCR service
  Services/            hotkeys, tray, settings, storage, clipboard, vault
  Native/              all Win32/GDI interop in one place
Caption.Core         pure .NET naming engine — no UI, no Win32, fully tested
  Slugger              text → stripe-pricing
  PiiFilter            emails, keys, cards, phones — always stripped
  WindowTitleParser    browser/terminal/document title idioms
  HeuristicNamer       title first, then OCR, then process, then timestamp
Caption.Core.Tests   45 tests of real-world window titles and adversarial text
```

## Building and running

Requires .NET 10 and the [winapp CLI](https://github.com/microsoft/winappCli).

```
dotnet build Caption.App/Caption.App.csproj
cd Caption.App && winapp run . --detach
```

Tests:

```
dotnet test Caption.Core.Tests/Caption.Core.Tests.csproj
```

## Settings

Right-click the tray icon → Settings. Save folder, whether the card appears,
auto-copy to clipboard, naming style (clean or dated), OCR naming, hotkey
remapping, start with Windows, and the BYOK clever-naming tier.

## Roadmap

### v1 — capture + smart naming *(in progress)*

- [x] Freeze-frame capture, area drag-select, window click-pick, fullscreen
- [x] Heuristic naming: window titles, on-device OCR, process fallback
- [x] PII stripping — emails, AWS/OpenAI keys, card numbers, phones
- [x] Post-capture card: rename-in-place, copy image, copy text, open folder
- [x] Filename dedup (`postfold.png` → `postfold-2.png`)
- [x] Tray icon, global hotkeys, settings window
- [ ] Start with Windows (wired in settings, needs verification)
- [ ] MSIX packaging + proper installable build
- [ ] Overlay dirty-rect updates (only repaint what changed — perf headroom)
- [ ] OCR quality pass: scale-up small captures before reading

### v1.5 — clever naming

- [ ] BYOK pipeline: OpenAI / Anthropic / Gemini, async post-save rename
- [ ] Rename reconciliation: card shows the improved name when it lands
- [ ] Per-provider model pickers, cost-aware image sizing
- [ ] Local-model experiment: small vision model, fully offline clever names

### v2 — the manager part of "screenshot manager"

- [ ] History: a real library view — search by name, date, source app, content
- [ ] Full-text search across OCR'd content of every capture ever taken
- [ ] Pinning: float a capture above everything as a reference
- [ ] Quick annotation: arrows, rectangles, blur (the PII eraser), crop
- [ ] Capture replay: re-open the exact region of the last shot

### v3 — beyond stills

- [ ] Scrolling capture for tall windows and web pages
- [ ] Screen recording to GIF/MP4, same naming treatment
- [ ] OCR-first workflows: copy text straight off the screen, no file at all
- [ ] Share targets: copy as markdown image, drag-out from the card

### maybe, if earned

- [ ] Text recognition in the overlay itself (select text regions, not pixels)
- [ ] Redaction presets: one-click blur of emails/names before sharing
- [ ] Multi-monitor-aware window picking across display boundaries
- [ ] Command palette for captures: type what you're looking for

## Principles

1. **Native or nothing.** The overlay is Win32 because Win32 is correct.
   The shell is WinUI 3 because it's the Windows UI framework. No exceptions.
2. **Private by architecture, not by policy.** On-device OCR, local naming,
   keys in the Credential Vault. The clever tier is opt-in and BYOK.
3. **Fast is a feature.** Capture-to-clipboard in well under a second.
   Nothing in the capture path may touch the network.
4. **Names are the product.** A screenshot you can't find is a screenshot
   you didn't take.
