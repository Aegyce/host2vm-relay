# Desktop UI design

## Direction

The main window uses the Windows app theme at startup. The settings rows and status overview follow VMNotify. The tinted sidebar, table headers, compact filters and full-height record views take cues from Clash Verge. A native Windows title bar retains system resizing, snap and keyboard behavior.

## Design tokens

- Input and editor default: 9pt, configurable from 8 to 10.5pt. Heading sizes follow the body font proportionally.
- ContentScale=0.8 adjusts logical design dimensions; the operating system effective DPI stays unchanged.
- Static whitespace uses SpacingScale=0.6. At the default scale, cards have 17 px of horizontal padding, 14 px of vertical padding and a 10 px gap.
- Typography, input frames, action buttons, editor frames and cards share factories. Native title-bar and taskbar icon sizes remain platform-driven.
- The main window and standalone script workspace share a minimum design size of 1100 × 700, adjusted by content scale, font size and Windows DPI and bounded by the monitor work area. Reducing spacing cannot shrink the window below the space required by larger text.
- Keep visible focus indication, hover/pressed/disabled states and normal Windows input/password/file picker behavior.
- A card highlights its border when an action is hovered or a field receives focus. The timer stops when the border reaches its target or the card leaves the screen. High contrast and reduced motion skip the animation.
- Numeric fields retain the Windows editor and range checks. Themed buttons adjust the value. Time fields accept 24-hour text and arrow keys. The archive accepts a typed date or a calendar selection.

## Navigation and pages

The overview opens first. Its shortcuts lead to virtual machine configuration, rules, Clash integration and schedule settings. The lower sidebar shows the active routing mode and a switch button. The overview has a connection summary and four shortcuts. The SSH form pairs address with port and username with authentication. Settings shortcuts scroll to each section without replacing the form. Alt+0 opens the overview. Alt+1 through Alt+6 retain the previous destinations (configuration, rules, Clash, logs, settings, About). Ctrl+Tab and Ctrl+Shift+Tab cycle through all seven pages. About returns to the previous page and provides repository links, release checks and verified installer downloads.

`PageHost` owns persistent page panels and switches their visibility in one layout transaction. The shell owns navigation labels and shortcuts. No hidden native tab header or `TCM_ADJUSTRECT` override is involved. Pages retain input and scroll position when hidden.

After the main window opens, it prepares one page at a time behind the active page. Preparation pauses during transitions and while the window is hidden or minimized. Returning to a page reuses its layout unless its size, DPI or hidden content changed. Text, inputs and list rows stay in place. The old page remains in front while the destination is arranged.

For 220 ms, the entire right pane moves a short distance and fades in over the previous page. The title, cards, lists and action bar share one clock with the navigation highlight. Tables move less than forms. `PageTransition` draws from two temporary buffers of the application's own content. It releases them when the effect ends. A second click starts from the current frame. The first input goes to the live controls and ends the overlay.

Resize, hide and close cancel motion. The timer stops between transitions. Windows reduced motion and high contrast disable animation. Panes larger than 8,388,608 pixels skip the overlay to limit memory use.

`PageScrollPanel` delegates scrolling and clipping to Windows. After visibility, scroll or size changes, it queues one invalidation of the complete child hierarchy. Multiple events share a pending callback. There is no redraw timer or synchronous `Refresh`/`DoEvents` inside layout. Rounded controls own their local painting only. Avoid manual content offsets and page-wide compositing styles that interfere with native input windows.

Virtual machine configuration groups identity and tunnel preferences. Private-key fields appear only for key authentication. UDP is a separately selectable capability; connection state distinguishes partial availability and host fallback.

The overview, sidebar, tray and inline details use the same `ConnectionPresentation`. A closed SSH session overrides any cached healthy lease and displays a red connection failure. UDP failure with TCP available is an explicit amber partial failure, including the startup/probe reason. Disabled UDP is not an error. Startup confirms the helper's protocol greeting before accepting its private SOCKS connection; remote exit 126 is reported as an execution-permission failure, and a startup timeout asks users to check pending VM security authorization.

Record pages place actions alongside the heading, then show search and filters, a resizable table and a compact status bar. At default scale, rules use 32 px rows and log events use 28 px rows. Both respect the current font height and DPI. Expanded instructions, the archive panel and selected log details take space from the table until it reaches its minimum height. Short windows can then scroll the page.

The rules table keeps source line identities when filtering or sorting. Edits, confirmed deletion and undo update the same draft as the bulk editor. Explicit save commits the draft and requests a Clash refresh.

The live log follows the newest row, pauses on selection or scrolling back and keeps a 1,000-line window. The archive writer uses local event dates, independently of filters, pause and clearing. Files reside in the active profile's logs directory.

SlimScrollHost clips the native scrollbars while retaining native focus and scrolling. The thumb expands on hover or drag and fades after inactivity. High contrast uses the native bars. Compact windows show a narrower icon rail with tooltips.

Clash integration separates script generation, TUN instructions and verification. Long setup instructions use disclosure rather than permanently occupying the page. UDP DNS prerequisites are documented separately; an HTTP SOCKS check is not advertised as a UDP or TUN test.

Settings shows the active profile path and offers open/change/default operations. Migration is gated while connected, confirms replacements and retains the original profile.

## Script workspace

The tray menu retains native keyboard navigation and dismissal. Its renderer reads the Windows app theme when opening, uses DPI-aware padding and subdued separators, and falls back to the system renderer in high-contrast mode. Windows 11 owns the outer rounded corners and shadow. Connection actions are enabled from the current session state; menu themes have isolated-desktop screenshot coverage.

The editor scrolls independently; generation, copy, save and return controls remain outside it. The workspace can scroll when larger fonts or Windows DPI require more space. Two selectors switch between editable source and read-only output in one borderless host. Both documents retain selection, undo and scroll state. The rounded frame fits the editor host without clipping its bottom edge.

Empty input generates a new script. Existing input is inspected and merged automatically, including complete programs, function-body fragments and prior managed output. Updating input invalidates stale output. The Windows preview normalizes hard line breaks; composition preserves user logic and reports managed-region conflicts. Ctrl+Enter generates and copies; Ctrl+Tab switches documents inside the workspace.

## Acceptance

Tests cover actual generated scripts, profile storage, native line counts, seven pages, authentication-field disclosure, keyboard focus, caption fit, scrolling and DPI transitions. Desktop screenshots are retained for 100/125/150/175/200%. Native 100% and injected high-DPI results are distinct. Real high-DPI monitors, cross-display moves, high-contrast themes and native file dialogs still require their respective physical environments.

Startup diagnostics observe natural paint events after repeated Settings/Connection switches without forcing a refresh or taking a `PrintWindow` capture first. Layout checks include the embedded script workspace, minimum window size and containment of the complete editor frame. `tests/run-startup-desktop.ps1` runs on an isolated desktop; `-SimulateDpi -ScalePercent 150` exercises synthetic scaling without changing the user's display settings. Use `-Theme Light` or `-Theme Dark` for an isolated theme override.
