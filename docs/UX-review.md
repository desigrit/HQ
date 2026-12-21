# HQ at 1920 × 720

**Design review of 1.2.0 and changes for 1.3.0** · December 21, 2026

The best moment in HQ is the first sentence. One touch gives speech most of the screen, leaves the room and playback controls within reach and moves the meters into the header. Protect that moment. The dashboard should be easy to read from the corner of the eye and easy to operate with one hand.

## What to keep

- **A quiet grid.** The balanced view uses 617, 618 and 617 px columns, two 302 px rows, 18 px side margins, 16 px gutters and 32 px corners. Extra space beside a single 286 × 109 favorite leaves its size and touch position familiar.
- **One clear first action.** The yellow 344 × 82 Listen button wins the squint test. The 80 px playback button, small light switches and 8 px Shelly Live dot carry the same accent at smaller scales.
- **A place to read.** With six cards, the caption area grows to 1150 × 600. The current line uses 59 px at weight 540 and earlier lines use 46 px at 450. Keep the 189 × 78 Stop control visible.
- **One graphics chart.** GPU usage stays solid and VRAM stays dashed. Both use the same 0 to 100 percent scale.

## Priorities and changes

| Priority | Evidence in 1.2.0 | Change in 1.3.0 |
| --- | --- | --- |
| P1 | The latest sentence occupies y=600–645. A four-second error at y=605–685 can obscure the words. The header can keep saying Listening after the audio source fails. | Put Hue and player failures in their own cards. Keep general notices clear of captions. Report preparation, download, connection, capture and recovery separately. Keep recent lines across source changes. |
| P1 | Tapping the visible Stop button in the 56% Settings preview dismisses Settings while audio continues. | Route the tap to Stop and give the preview a full-size Stop captions button. Clear the words and restore the saved layout in one action. |
| P2 | In a 551 × 244 weather card, the weekday and icon boxes overlap by 10.5 px. A tall 376 × 620 media card leaves only 182 px for the title. | Measure the longest forecast value. Use a horizontal pair where it fits and separate rows for narrow columns. Above a two-line title, center the cover in tall, narrow cards. |
| P2 | Only the first 7 px of the Dusk label open the palette. Compact favorites lose their brightness marker. | Extend the palette hit area through the scene name, preserve the switch zone and let a swipe start anywhere. Keep the marker visible, cap pale fills and use full-opacity scene text. |
| P2 | The pencil only resizes. An accidental preset tap drops both manual dimensions. Leaving Devices loses unsaved fields. | Drag or select two cards to swap. Stage order and size together with Save and Cancel. Show manual dimensions and Undo. Keep validation beside each device and require save or discard before leaving changed fields. |

## Detail checklist

| Area | Specification |
| --- | --- |
| Headers | Center icons and text at y=33. Use a 24 px inset, 22 px icon and 8 px gap. Compact headers use an 18 px inset and 20 px icon. Add a trace for performance and keep the playback waveform. |
| Typography | Use Segoe UI Variable. Set fixed headings to 24/600, player and city labels to 22/600 muted and compact titles to 20/600. Standardize letter spacing by role. Use tabular figures for the clock, wattage, percentages, network speeds and playback times. |
| Live readings | Keep watts and degrees prominent with looser tracking. Keep the one-hour graph and yellow endpoint. Use a shared Mbps or Gbps label for both network directions and increase the VRAM label contrast in Light. |
| Playback | Preserve the 47 px seek target. Improve the remaining track contrast. In the tall layout use a centered 30 px title and 21 px artist. Let Left and Right seek five seconds. |
| Weather | Keep a single tap target for the whole forecast. Teach the hours/days switch in Settings. Fit 16 px compact labels where space permits and keep precipitation on a separate baseline. |
| Lights and power | Keep the palette inline with the percentage. Raise the 18 × 3 brightness marker from 26% to 48% opacity. Add visible keyboard focus and a one-minute step through power history. Teach these gestures during setup. |
| Layout editor | Show a grip, name, dimensions, selected source and drop destination. Ignore drops in gutters. Allow two taps or Tab and Enter, use 8 px resize steps and respect Windows animation preferences. Save order independently of card identity. |
| Settings | Strengthen the current tab and expose selected tabs, sources and presets to assistive technology. Keep model choice in Captions. Explain the recommendation and show estimated delay before download when available. |

## Usability baseline

Two independent reviews compared the native Windows captures, layout code, colors and input handling for 1.2.0. The baseline scored **28/40, Good**.

| Nielsen heuristic | /4 | Key finding |
| --- | --- | --- |
| Visibility of system status | 3 | Preparation can look like active capture. |
| Match with the real world | 3 | A delay estimate helps people choose a model. |
| User control and freedom | 3 | Stop must work from Settings. |
| Consistency and standards | 3 | Heading insets and weights differ. |
| Error prevention | 3 | Replacing a manual size needs Undo. |
| Recognition over recall | 2 | Brightness, history and forecast gestures are easy to miss. |
| Flexibility and efficiency | 3 | Reordering and keyboard adjustment are missing. |
| Aesthetic and minimalist design | 3 | Compact weather crowds labels while tall media wastes space. |
| Error recovery | 2 | A temporary message can disappear before a device is fixed. |
| Help and documentation | 3 | Gesture guidance belongs beside setup. |

**Cognitive load is moderate.** Three of eight checks flagged grouping, choice count and recall. Six model rows and seven swatches take longer to scan than the three audio sources. The recommendation and setup hints reduce the need to remember instructions. The most uncertain moment is waiting for audio to connect. The first readable sentence and an immediate, reliable Stop are the most reassuring moments.

**Jordan, first use.** After pinning a light, Jordan can see a switch but miss that the whole row adjusts brightness. Teach the swipe on the same screen as pinning.

**Sam, captions and keyboard.** A transient error can hide speech. Invisible focus can make it hard to return to a light or navigate a timeline. Keep live text unobstructed and give secondary actions keyboard equivalents.

**Alex, frequent use.** One tap on M can discard careful manual sizing. Keep Undo within the row and make the entire layout edit reversible until Save.

## Checks for future changes

- Can a user stop from every visible Stop button and see all words clear immediately?
- Do four days and four hours fit at 345 × 244, 351 × 292, 551 × 244 and the balanced size?
- Can a user reach the same order by drag, two taps and keyboard, then recover it after hiding a card or restarting HQ?
- Does Listen remain the first target when the labels are too far away to read?
