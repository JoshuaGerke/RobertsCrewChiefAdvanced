# Radio output modes

Select **Radio mode** in the RRCA cockpit. This changes automatic speech, without disabling telemetry, session observers, fuel calculations, driver memory or the existing AI push-to-talk button.

| Mode | Automatic Crew Chief | Automatic AI | AI questions |
| --- | --- | --- | --- |
| Normal radio | Existing RRCA settings | Existing RRCA settings | Available |
| Classic Crew Chief + AI on demand | Existing Crew Chief engineer/spotter settings | Off | Available |
| On-demand answers only | Off, including automatic warnings | Off | Available |

New installations default to Normal. The selected mode is saved and restored on the next launch.

## Switching while driving

- **Ctrl+Shift+F10** cycles Normal → Classic + AI on demand → Answers only → Normal. It also works while RRCA is minimised and before a simulation is started. The hotkey is registered only while the application is open; if another application already owns it, use the cockpit selector or a controller button.
- Assign **Funkmodus wechseln (Normal / klassisch + KI-Fragen / nur KI-Fragen)** / `cycle_ai_radio_mode` in Crew Chief's controller assignments for a wheel/button-box control. This uses Crew Chief's normal running controller listener. Existing push-to-talk assignments are unchanged.
- A mode change is confirmed once by Sara, or another enabled team member. This is a response to the driver's switch and remains audible in answers-only mode. Rapid changes invalidate older confirmations.

The cockpit labels and help follow the interface-language selector (DE/EN/ES). Spoken confirmations follow the separate **AI & radio → Radio language** setting. Selecting an English interface does not change German radio. Automatic radio-language selection follows Windows, as for the rest of RRCA.

## Behaviour when resuming normal radio

Observers continue processing while speech is quiet. For example, three laps driven in hybrid mode still update lap/fuel state; returning to Normal must not turn the fourth lap into a new first measured fuel lap. Suppressed automatic calls are consumed, rather than replayed as a backlog. In-flight automatic speech is rechecked before playback, and blocked queued/current NAudio speech is discarded/interrupted. Explicit driver answers are preserved.

Urgent automatic AI calls also use RRCA's existing `ai_team_reply_` queue. These modes distinguish explicit driver replies from automatic calls with a separate clip flag; the queue name alone does not grant permission to speak.

Speech generation uses the existing configured voice provider. The short fixed mode confirmations do not require a language-model request. Voice-provider availability and the existing audio-backend capabilities still apply.
