# UI guide for page work

Plain built-in WinUI 3 controls and the colour tokens for every colour. Every page must be centred and usable from
960x540 to 4K, in light and dark, with full keyboard use, screen-reader names and no clipped text. The UI walk checks
the layout part of that on every state file.

The one rule: presentation is free, features are not. A page shows llmfit's own numbers, words and
verdicts. It never works out a number, score, verdict, estimate or piece of advice llmfit did not produce. Keep
llmfit's terms exactly (Perfect, Good, Marginal, Too tight; run modes; score names; units and rounding). A missing value
shows as `-`.

## Where things are

| What | Where |
| --- | --- |
| Shell: title bar, side menu, page frame, shortcuts, Help | `MainWindow.xaml(.cs)` |
| Routes (menu, navigation, snapshot) | `Navigation/Routes.cs` (one entry per `LlmFitWindows.Core.AppPage`) |
| Page base class (`IsReady`, `Route`, `State`, shortcuts, the centred column) | `Pages/AppPageBase.cs` |
| Pages | `Pages/<AppPage>Page.xaml(.cs)` |
| Colour tokens, text styles, card and chip styles | `Themes/Tokens.xaml` |
| Light and dark switch | `Themes/TokenColors.cs` (`Appearance`) |
| Shared controls | `Controls/*` |
| Snapshot tool, layout checks and the walk | `Snapshot/Snapshot.cs`, `Snapshot/LayoutCheck.cs`, `Snapshot/Walker.cs` |
| UI walk states | `llmfit-windows/tests/ui-states/*.json` (`Snapshot/UiState.cs` reads them) |
| Start-up, shutdown, single instance, error dialog | `Program.cs`, `App.xaml.cs`, `SingleInstance.cs`, `ErrorReporter.cs` |
| Launch options and the log file | `Launch/LaunchOptions.cs`, `Launch/FileLogger.cs` |
| Settings and the data folder | `LlmFitWindows.Core/Settings/` |

## Fill in a page

You change only your own page file (`Pages/<AppPage>Page.xaml` and `.xaml.cs`, plus new files of your own). Never
change the shell, the routes or the tokens; ask the maintainer first.

1. Keep the root `<pages:AppPageBase ...>`, the title `TextBlock` with `Style="{StaticResource PageTitleStyle}"` and
   `AutomationProperties.HeadingLevel="Level1"`, and the `<ScrollViewer Style="{StaticResource PageScrollViewerStyle}">`
   around the content. Its content is the page column: give it `MaxWidth="{StaticResource PageColumnMaxWidth}"`
   (1200; `PageColumnMaxWidthWide` 1360 for wide tables, `PageColumnMaxWidthReading` 1000 for About, Updates and
   Settings). `AppPageBase` centres the column right of the menu, with the menu open or closed, and sets its margins.
   Never set that content's `Margin` or `Width` in page code. A page with a fixed header outside the scroll area uses
   `AppPageBase.CentreColumn(width, maxWidth, PageMargin.Left)` and overrides `LayoutColumn` so the walk can measure it.
2. **Set `IsReady = true` when the content for the current state is on screen, including a loading, empty or error
   state.** The snapshot waits up to 20 s for it.
3. Run llmfit off the UI thread (`await` the Core runner). You come back on the UI thread after `await`. Events from
   other threads: `DispatcherQueue.TryEnqueue(...)`.
4. `Route.Parameter` is the model name on ModelDetail. Open a model from any page with
   `AppPageBase.OpenModel(name)` (the name exactly as llmfit prints it; it may hold `/` and `:`). Other pages:
   `App.MainWindow!.Navigate(AppPage.Compare)`.
5. In a snapshot, walk or `--state` run (`AppPageBase.IsToolRun`), never run llmfit and never open a browser. Draw the
   page from `AppPageBase.StateData` (the state file's `data` object) instead.
6. Keyboard: override `HandleShortcut(AppShortcut s)` and return true only when the page used it. `Search` (Ctrl+E or
   Ctrl+F), `Refresh` (F5), `Cancel` (Esc).
7. AutomationIds: `<Page>_<Control>` on every control a user can press (`Models_Search`). Icon-only buttons also get
   `AutomationProperties.Name`. Every control must be reachable with Tab and work with Enter or Space.
8. A disabled control shows its reason in visible text beside it. No dead buttons: a feature that is not built has no
   button.
9. Closing: the shell already asks before closing while llmfit's long command runs (download, run, bench, update,
   hf-search) and stops it on exit. A page with other work of its own calls `AddCloseCheckWhileShown(() => ...)`
   once in its constructor: return one sentence ("A model download is still running.") or null. The shell asks every
   check and shows one dialog; a check that throws or does not answer within 5 s counts as "may be running". For a
   stop step use `AddShutdownStepWhileShown(...)` (background thread, 10 s). Both stay registered only while the page
   is shown. `App.AddCloseCheck` and `App.AddShutdownStep` return an `IDisposable` for anything else.
10. Empty and error states use `controls:EmptyState`; loading uses `controls:LoadingBlock`. Never a blank area.

## Tokens and controls

**Brushes** (always `{ThemeResource XBrush}`, never a colour in a page):

| Role | Brushes |
| --- | --- |
| Surfaces | `ContentLayer`, `CardFill`, `CardStroke`, `StrokeStrong`, `Divider`, `SurfaceAlt`, `SelectedFill`, `NavPane` |
| Text | `TextPrimary`, `TextSecondary`, `OnAccent` |
| Action and focus | `Accent`, `AccentFill`, `Focus`, `Marker` (menu selection bar) |
| Meters | `Memory`, `Speed`, `MeterTrack`, `MeterTrackStroke` (give any track `BorderBrush=MeterTrackStroke BorderThickness=1 BackgroundSizing=OuterBorderEdge`, so 0% and 100% differ in High contrast) |
| Fit bar | `FitPerfectBar`, `FitGoodBar`, `FitMarginalBar`, `FitTooTightBar` (the parts of the fit bar on Models; always beside llmfit's word and count) |
| llmfit fit levels | Perfect: `PositiveSolid` + `OnPositiveSolid`. Good: `PositiveFill` + `PositiveText`. Marginal: `CautionFill` + `CautionText`. Too tight: `CriticalFill` + `CriticalText`. Always with the word and an icon, never colour alone |

**Type ramp** (Segoe UI Variable; semibold, never bold): `AppDisplayTextStyle` 40/48, `AppTitleTextStyle` and
`PageTitleStyle` 28/36, `AppSubtitleTextStyle` 20/28, `AppBodyTextStyle` 15/22, `AppSecondaryTextStyle`,
`AppBodySmallTextStyle` 14/20, `AppBodySmallSecondaryTextStyle`, `AppCaptionTextStyle` 12/16,
`AppSectionLabelTextStyle`.

**Spacing and shapes**: `Space4/8/12/16/24/32/48`, `CardGap` 12, `SectionGap` 24, `PageMargin` 32,
`PageMarginNarrow` 24 (below 1000 px wide). Styles: `CardBorderStyle`, `CardBorderLargeStyle`, `ChipBorderStyle`,
`PillBorderStyle` (fit levels), `BadgeBorderStyle`, `InfoButtonStyle`, `OverflowChipButtonStyle`,
`PageScrollViewerStyle`, `PageHeaderRowStyle`, `PageHeaderTitleStyle`, `PageHeaderButtonStyle`.

**Motion**: `Motion.Enabled` / `Motion.Run(Action<double>)` (333 ms grow) and `PageMotion.FadeIn` (167 ms). Off when
Windows animations are off and always off in snapshot and walk runs.

Controls (`xmlns:controls="using:LlmFitWindows.App.Controls"`). A control never works a number out.

| Control | Main properties |
| --- | --- |
| `EmptyState` | `Glyph`, `Title`, `Body`, `ActionText`, `ActionAutomationId`, `ActionToolTip`, event `ActionClicked` (no text = no button) |
| `LoadingBlock` | `Text` (what is happening), `ShowSkeleton` |
| `SettingsRow` | `Glyph`, `Header`, `Description`, `Action` (any control) |
| `MetricTile` | `Label`, `Value` (text as llmfit printed it; empty shows `-`), `Unit`, `Note` |
| `BarMeter` | `Value`, `Maximum`, `Label`, `ValueText` (only for values llmfit gave, such as memory used of available) |
| `LabelChip` | `Text`, `Reason` (tooltip and help text) |
| `InfoButton` | `Text`, `Title`. The (i): tooltip on hover or focus, flyout on click or Enter. `Explain.Tip(element, text)` adds a plain tooltip |

Page helpers: `PageHeadings` (one level-1 heading in every state), `StickyScroll` (keeps a header visible while the
page scrolls), `PageMotion`.

Light and dark: `Appearance.Current`, `Appearance.Set(ThemeChoice.Light | Dark | System)`, `Appearance.Choices`
(labels). The window follows at once and the choice is saved in settings.json.

Colour-blind friendly colours (blue and orange instead of green and red): `Appearance.ColourBlindFriendly` and
`Appearance.SetColourBlindFriendly(bool)`. They are the `ColourBlind...Color` tokens, for `Positive`, `Caution`,
`Critical` and the fit bar only. A page does nothing for it: it uses the brushes above, or `Tint` in code.

## UI walk states

One JSON file per state in `llmfit-windows/tests/ui-states/`. Adding a file adds the state; nothing else changes.

```json
{
  "name": "models-nothing-fits",
  "page": "Models",
  "parameter": null,
  "description": "One line: what this state shows.",
  "data": { "anything": "your page reads" }
}
```

- `name` is the file name without `.json`. `page` is an `AppPage` name (not Help). `parameter` is the route
  parameter (ModelDetail: the model name). `data` is yours: read it with `AppPageBase.StateData`.
- Name your files `<page>-<what>.json` (the shell's own are `shell-*.json`).
- The walk draws every file at 960x540, 1366x768, 1920x1080 and 3840x2160, in light and dark.
- Compare: `"comparePage": "last"` in `data` opens its tables on the last models (the metric names stay beside them).

## Snapshots and the walk

```powershell
$exe = "llmfit-windows\src\LlmFitWindows.App\bin\Debug\net10.0-windows10.0.26100.0\win-x64\LlmFitWindows.exe"
# One picture (writes .png, .window.png and .log). The window opens off-screen and never takes focus.
Start-Process $exe -Wait -ArgumentList '--snapshot','models','"<folder>\models.png"','--theme','Dark','--state','models-nothing-fits','--size','1366x768'
# Every state x 4 sizes x 2 themes.
Start-Process $exe -Wait -ArgumentList '--walk','"<folder>"'
```

The exe is a Windows app, so PowerShell does not wait for it unless you use `Start-Process -Wait`.
Run it from a short folder path, and not two at the same time.
Options: `LLMFITWINDOWS_WALK_FILTER=models-nothing-fits,about-filled` (only those
states), `LLMFITWINDOWS_WALK_SIZES=960x540` (only those sizes), `LLMFITWINDOWS_WALK_PARALLEL=2` (1 to 4; the 4K
pictures always run one at a time). Without `--size` a snapshot uses the start size. `--pane compact` closes the menu
to icons on a wide window.

Each snapshot fails (exit 2) on: an unknown route; a missing or broken state file; a state for another page; a page
error; the window not at the size asked for; the menu not collapsed below 1008 px or not open from 1008 px; and these
layout checks (`Snapshot/LayoutCheck.cs`):

- **off-centre**: the page column's left and right gaps differ by more than 2 px;
- **overflow**: an element sticks out past the column's left or right edge (an inner horizontal scroll area is fine);
- **clipped text**: text in the page, the title bar or the open menu's header is trimmed or drawn smaller than it
  needs;
- **overlap**: two pieces of text or two controls drawn over each other.

Exit 3 means the page did not set `IsReady` within 20 s. The walk writes `walk.log` (one line per failed case: empty
means all is well) and `walk-summary.txt`. Snapshots and walks get their own data folder and never touch the user's
settings. **Open the PNGs and look at them**, in light and dark. A clean walk proves the layout, not the look.

### Prove the checks

A state whose `data` holds `"layoutProbe": "<kind>"` gets one known-broken thing (tool runs only), added by the
snapshot after the page is ready. Each such snapshot must fail with the matching check. The kinds are listed in
`Snapshot\LayoutProbe.cs`: `overflow`, `clip`, `clip-button`, `clip-runs`, `clip-vertical`, `clip-wrap`, `clip-wrap-button`, `clip-menu` (needs the
menu open, 1366 wide or more), `overlap`, `overlap-visual`, `offcentre`, `theme` and `dropped` (the probe is removed
again, as a page that rebuilds its column would). An unknown kind, a page with no column to put the probe in, or a
probe gone by the time the checks run is an error too. Put probe states only in the build output's `ui-states\`
folder while you test, never in `tests/ui-states` (they fail on purpose).
