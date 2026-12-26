# RRCA – Rob's Race Crew Advanced

**The Crew Chief 4.0 extension with real AI.**

[![Downloads](https://img.shields.io/github/downloads/JoshuaGerke/RobertsCrewChiefAdvanced/total?label=Downloads&color=b9ef35)](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/releases/latest)

**English** · [Deutsch](README_DE.md) · [Español](README_ES.md)

**Optional on-demand radio:** Keep classic Crew Chief announcements with AI only when asked, or silence automatic speech while retaining AI questions. [Radio modes and controls](docs/radio-output-modes.md).

> **New in Alpha 0.56 – running gaps, a steadier crew, key calls until you have heard them.**
>
> - **Running gaps in a fight.** Ben tracks the cars ahead and behind all the time. He speaks up when you are closing in, when the car ahead loses time, when you are in range and when the two ahead of you swap places, plus the state of play about once a lap. If it is for the win or the podium, he says so. Under a local yellow the gaps calmly go on; only the call to attack waits. Too much or too little? Say “gaps less often” or “gaps more often”.
> - **Times spoken clearly in German.** In German radio the voice now gets lap times, gaps and numbers as words. It used to stumble over digits such as “1:48,788”.
> - **Key calls stay until you have heard them.** Your position, the last laps, your own retirement, and retirements and pit stops across the field stay queued until they were audible or are no longer true. They used to get lost when the radio was busy or Sara cut in. If it gets late, you only get the short form with the situation as it is now.
> - **Finish and debrief are right.** If you cross the line side by side, the finish call waits a moment until the order is settled. The spotter no longer cuts off the finish call and the debrief, and a lap struck only at the line does not count as your best.
> - **Fewer false alarms.** No more “spin” for cars whose reported track position merely jumps. In a close fight there is no call about cold tyres, and top speed is one short sentence.
> - **More accurate per sim.** RaceRoom: correct class position in mixed fields, and your own retirement is announced. LMU with several classes: “green” only once your car is released. AMS2: your retirement no longer counts as a finish. iRacing: corner names are back; they were missing since the game started sending track names in quotation marks. In every sim the safety car no longer counts as an opponent, and laps under full course yellow no longer distort best lap and fuel use.
> - **Faster answers if you want them.** Quick answers can use OpenRouter's express access. It saves about 0.15 seconds but costs twice as much per request there. Express access is off by default. To switch it on: **AI & radio** → **Models & responses** → **Express access (OpenRouter)** → **On · faster, double price**, then restart Crew Chief.
> - **Wishes just for now.** If you say “just for this session”, the crew no longer stores it for good.
>
> Older changes from Alpha 0.32 to 0.54 are listed under [14. Version history](#14-version-history).
>
> **Radio commands while driving.** Press push-to-talk and say:
>
> | Say | What happens |
> |---|---|
> | **"Spotter off"** / **"Spotter on"** | Only Sara's side calls (left, right, clear). She always calls yellows, crashes, slow cars and the safety car. |
>
> This takes effect at once and holds until you restart RRCA, also from qualifying into the race and in realistic spotter mode. There is no radio amount any more: the crew always talks as the race requires. Events come at once, the cars ahead and behind most often, even more in a battle, and technical reports when there is room.

RRCA is a free, unofficial extension for [Crew Chief V4](https://gitlab.com/mr_belowski/CrewChiefV4). It gives you a pit crew of three voices that you can talk to during a race:

- **Ben** watches the race and handles strategy.
- **Mik** is your race engineer for the car, tyres and fuel.
- **Sara** is your spotter and warns you about cars next to you. She runs on your PC and never waits for the internet.

You press a button on your wheel, ask a question in plain words, and the crew answers using the live data from your sim. If the sim does not provide a value, the crew says so instead of making something up.

> **Test version.** The crew speaks **English, German or Spanish**, you choose. The app window is available in the same three languages and follows your Windows language. Calls can be wrong, late or missing. For racing simulators only.

> **Sim focus.** RRCA is tuned best for **iRacing**, **Automobilista 2**, **RaceRoom** and **Le Mans Ultimate**. We check every version in real races with these sims. **Assetto Corsa EVO** is supported but less tested so far. Other sims that Crew Chief supports work too, but are less polished so far.

**[Download the latest version](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/releases/latest)** · The download also contains an illustrated step-by-step guide: `GUIDE_RRCA_EN.pdf`.

RRCA is free. If it made your race better and you have a fiver left, you can [buy us a coffee on Ko-fi](https://ko-fi.com/robertscrewchiefadvanced).

---

## Contents

1. [What you need](#1-what-you-need)
2. [What are OpenRouter and ElevenLabs?](#2-what-are-openrouter-and-elevenlabs)
3. [What does it cost?](#3-what-does-it-cost)
4. [Create your OpenRouter key](#4-create-your-openrouter-key)
5. [Create your ElevenLabs key](#5-create-your-elevenlabs-key)
6. [Install RRCA](#6-install-rrca)
7. [Set up RRCA](#7-set-up-rrca)
8. [Your first test](#8-your-first-test)
9. [Problems and answers](#9-problems-and-answers)
10. [Data and privacy](#10-data-and-privacy)
11. [Updates, uninstalling and reporting bugs](#11-updates-uninstalling-and-reporting-bugs)
12. [Technical details](#12-technical-details)
13. [Licence and thanks](#13-licence-and-thanks)
14. [Version history](#14-version-history)

---

## 1. What you need

- A Windows PC, 64-bit (tested on Windows 11). Windows 10 and 11 normally already have the two Microsoft components RRCA needs: **.NET Framework 4.8** and the **Microsoft Edge WebView2 Runtime**. If one is missing, RRCA tells you; download it only from microsoft.com.
- A racing sim that Crew Chief supports, for example RaceRoom, Automobilista 2, Assetto Corsa Competizione, iRacing, rFactor 2 or Le Mans Ultimate.
- A **microphone** (your headset microphone is fine) and a **free button on your wheel** for talking to the crew.
- An **internet connection** while you drive.
- Two online accounts: **OpenRouter** and **ElevenLabs**. Both are explained below, step by step.

You do **not** need any programming knowledge, Python, SimHub or anything else.

## 2. What are OpenRouter and ElevenLabs?

RRCA itself is free. To understand your questions and to speak with natural voices, it uses two online services. You open an account with each, top it up with a small amount, and RRCA uses that balance. The money goes to these services, not to us.

| Service | What it does for you | Website |
|---|---|---|
| **OpenRouter** | The "brain". It turns your spoken question into text and lets Ben and Mik think up a fitting answer. OpenRouter is a marketplace that gives access to many AI models with one account and one balance. | [openrouter.ai](https://openrouter.ai) |
| **ElevenLabs** | The "voices". It turns the crew's answers into natural speech, so Ben, Mik and Sara sound like real people. | [elevenlabs.io](https://elevenlabs.io) |

Each service gives you an **API key**. That is a long password made of letters and numbers that you copy into RRCA once, so RRCA is allowed to use your account. Treat it like a password: never post it in a forum or show it in a screenshot.

## 3. What does it cost?

Prices as of **November 2026**. Prices change, so please check the providers' websites before you pay.

**OpenRouter** (prepaid, pay as you go)
- You buy credit in advance, for example 10 US dollars. OpenRouter adds a fee of 5.5 % (at least 0.80 USD) when you top up by card.
- RRCA uses a fast, low-cost model for radio answers by default and a stronger model only for longer analyses while you stand in the pits. Speech recognition costs about 0.0045 USD per minute of speech.
- Rough estimate: **a 30-minute race usually costs a few cents, rarely more than 0.25 USD.** This depends on how much you talk to the crew.
- OpenRouter may expire unused credit after one year.

**ElevenLabs** (monthly plan or pay as you go)
- **Free:** 0 USD, about 10,000 characters per month. That is enough to try things out, but not for regular racing, and not every voice can be used on the free plan.
- **Starter:** about 6 USD per month (the first month was 1 USD at the time of writing), about 75,000 characters per month. **Recommended to start with.**
- Higher plans exist if you race a lot.
- Once, during setup, RRCA prepares the crew's standard calls and Sara's spotter calls. That uses roughly 15,000 to 25,000 characters one time.
- After that, a typical race uses roughly 3,000 to 10,000 characters, depending on how much you talk to the crew and how much happens in the race.

**Tips to keep costs under control**
- Set a **spending limit** on each key (explained below).
- Start with a small top-up (for example 10 USD at OpenRouter and the Starter plan at ElevenLabs).
- In RRCA, the setting **Maximum AI calls per session** (default 300) limits how often Ben and Mik may ask the AI in one session.
- Both websites show exactly what you have used. RRCA also shows an estimate for today and this month under **Team & voices** → **Usage**, and warns when less than 10 % of your ElevenLabs characters are left.

These numbers are estimates, not a guarantee. Your actual costs appear in your accounts.

## 4. Create your OpenRouter key

1. Go to [openrouter.ai](https://openrouter.ai) and click **Sign in** (top right). You can sign in with a Google account or with your e-mail address.
2. Open **Credits** ([openrouter.ai/settings/credits](https://openrouter.ai/settings/credits)) and click **Add Credits**. Pay a small amount, for example 10 USD, by card.
3. Open **Keys** ([openrouter.ai/settings/keys](https://openrouter.ai/settings/keys)) and click **Create Key**.
   - Name: for example `RRCA`.
   - **Credit limit:** enter an amount, for example `5`. The key then stops when this amount is used up.
4. Click **Create**. The key is shown **only once**. It starts with `sk-or-`. Copy it immediately (select it, then press Ctrl+C) and keep it somewhere safe, for example in a password manager.

## 5. Create your ElevenLabs key

1. Go to [elevenlabs.io](https://elevenlabs.io) and click **Sign up**. Confirm your e-mail address.
2. Choose a plan under **Pricing** or in your account settings. **Starter** is the safe choice (see costs above).
3. Choose voices: open the **Voice Library** (sometimes called "Voices" → "Explore"). Filter by your radio language (for example **English**) and listen to a few. Pick three you like, one each for Ben, Mik and Sara (a female voice suits Sara), and click **Add to my voices**. Only voices in "My voices" appear in RRCA later.
4. Create the key: in your account, open **API Keys** (usually under **Developers** or in your profile menu) and click **Create API key**.
   - Name: for example `RRCA`.
   - Permissions: **Text to Speech: Access** and **Voices: Read** are enough. You can leave everything else off.
   - If offered, set a **credit limit**.
5. Copy the key (it starts with `sk_`). It is usually shown **only once**.

## 6. Install RRCA

1. Download `RobertsCrewChiefAdvanced.zip` from the [download page](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/releases/latest).
2. Right-click the ZIP → **Extract All…** and choose a new folder, for example `C:\Simracing\RRCA`. Do not extract it into an existing Crew Chief folder.
3. In the new folder, double-click **CrewChiefV4.exe**. If Windows shows a blue "Windows protected your PC" message, click **More info** → **Run anyway**. This appears because the program is new and not signed.
4. The RRCA window opens. The classic Crew Chief window is minimised in the taskbar behind it; both belong to the same program.

**Already using Crew Chief?** No problem. RRCA keeps its own profiles and sounds and does not change your existing Crew Chief. Do not run both at the same time.

## 7. Set up RRCA

Do all of this while the sim is closed or while you are standing in the pits, never while driving.

**a) Choose your languages.** At the top right, under **Interface language**, you can switch the window between English, Deutsch and Español. The language the crew speaks is set separately under **AI & radio** → **Radio language** (Automatic follows your Windows language). If you change the radio language later, run **Prepare radio clips** and **Generate Sara spotter pack** again (step c) and restart RRCA.

**b) Enter your keys.** Go to **Team & voices** → **Services & keys**.
- Paste the OpenRouter key into the field **OpenRouter (Ben, Mik, speech recognition)** (click into the field, press Ctrl+V) and click **Save**.
- Paste the ElevenLabs key into the field **ElevenLabs (voices)** and click **Save**.
- Click **Test connection**. RRCA shows whether the connection works.

**c) Give the crew their voices.** Still under **Team & voices**:
1. Click **Load voice list**. Your voices from "My voices" at ElevenLabs appear.
2. Choose a voice for Ben, Mik and Sara and listen with **Test**.
3. Click **Prepare radio clips**. This creates the standard calls once and takes a few minutes.
4. Click **Generate Sara spotter pack**. Wait until it is finished.
5. **Close RRCA completely and start it again.** Sara's warnings only work after this restart.

**d) Microphone and talk button.**
1. Under **Team & voices** → **Devices & push-to-talk**, choose your microphone.
2. Click **Crew Chief window** to bring the classic window to the front.
3. In the classic window, choose your wheel in the controller list, select the action **"KI-Team anfunken"** (this name is German: "call the AI team") and click **Assign**. Then press the button on your wheel you want to use. If you cannot see the action, click **Add/Remove Actions** first.
4. Go back to the RRCA window. You can minimise the classic window again.

**e) Your name.** Under **AI & radio** → **Your driver profile**, enter your name and, if you like, a short radio name (for example "Rob"). Click **Apply** at the bottom.

**f) Your sim.** On the **Cockpit** page, switch on **Detect game automatically**. RRCA then starts the crew by itself when your sim is running. Alternatively, choose the sim from the list and click **Start**. Make sure telemetry or shared memory is switched on in the sim's own settings; Crew Chief's documentation explains this for each sim.

**g) Radio reports.** There is no radio amount to set; the crew always talks as the race requires. Under **AI & radio** → **Scheduled radio reports** you only switch topics on or off. The crew sets the rhythm: in short races up to 15 minutes each technical topic comes once or twice, more often in longer races. The cars ahead and behind come most often, twice as often in a close battle. Calm phases bring tyres, damage, weather and track temperature; in a battle the technical reports wait. Events such as damage, penalties, yellows or best laps always come straight away.

## 8. Your first test

1. Start your sim and sit in the car in the pits.
2. RRCA should show your sim as connected, and the crew greets you.
3. Hold your talk button, ask something simple, for example *"How much fuel do I have?"*, and release the button.
4. Mik should answer within a few seconds.
5. Then drive a short practice session before your first race.

## 9. Problems and answers

**The crew says nothing.**
Check that the sim shows as connected in RRCA, that telemetry is enabled in the sim, and that your keys passed **Test connection**. Look at your OpenRouter and ElevenLabs balances.

**Sara does not warn me.**
Run **Generate Sara spotter pack** again, wait until it is finished, and restart RRCA. A red hint in the window explains what is missing.

**The voice list is empty.**
Add voices at ElevenLabs to **My voices**, then click **Load voice list** again. Check that the key has the permission **Voices: Read**.

**My question is not understood.**
Hold the button a moment before you speak and release it only after you have finished. Speak in your radio language. Check the selected microphone.

**It suddenly stopped talking.**
Your balance or monthly characters may be used up, or the key's credit limit was reached. Check both websites.

**Crew Chief's classic English voice commands do not work.**
These old commands use the Windows speech recogniser. Install English with speech recognition in Windows (Settings → Time & language → Language & region). Ben, Mik and Sara do not need this.

## 10. Data and privacy

- When you talk to the crew, your spoken question, the relevant race data and, if driver memory is on, matching notes are sent to OpenRouter and the AI model it uses. The text to be spoken is sent to ElevenLabs. The providers' own privacy rules apply: [OpenRouter privacy](https://openrouter.ai/privacy), [ElevenLabs terms](https://elevenlabs.io/terms-of-use-eu).
- Microphone audio is only recorded while you hold the talk button. No full recordings are stored.
- At startup RRCA asks GitHub whether a newer version exists. No personal data is sent.
- Your keys are stored encrypted for your Windows user (Windows DPAPI) and are never included in the download.
- The option **Send driver names to the AI** is off for new profiles.
- Driver memory stores notes and preferences on your PC only. It does not train any AI model.

## 11. Updates, uninstalling and reporting bugs

- **Update:** when a new version is available, RRCA shows an **Install update** button at the top. Click it and confirm: RRCA downloads and checks the update, restarts, and keeps your keys, profiles and memory. Alternatively download the new ZIP and extract it over your RRCA folder while RRCA is closed. If you have edited your own radio lines in `Rennfunk.*.json`, back them up first, because the update overwrites these files.
- **Do not** install the normal Crew Chief installer or its updates over the RRCA folder. Keep your normal Crew Chief, if you have one, in its own folder.
- **Uninstall:** close RRCA and delete the RRCA folder. Your personal data (see the table below) stays until you delete it yourself.
- **Report a bug:** open an [issue on GitHub](https://github.com/JoshuaGerke/RobertsCrewChiefAdvanced/issues) or write in the [thread on virtualracing.org](https://forum.virtualracing.org/threads/rrca-erweiterung-freier-ki-boxenfunk-fuer-crew-chief-v4.146346/). Please include the version (`VERSION.txt` in the RRCA folder), sim, track, time and what you heard. **Never post your keys.** Please do not contact the Crew Chief team about RRCA.

## 12. Technical details

### Where RRCA stores data

"Documents" means your Windows Documents folder (it can be redirected to OneDrive). Each folder is only created when the related feature is used.

| What | Where |
|---|---|
| Profiles | `Documents\RRCA\CrewChiefV4\Profiles` |
| Controller settings | `…\Profiles\ControllerData` |
| Logs | `Documents\RRCA\CrewChiefV4\DebugLogs` |
| AI radio log, when enabled | `Documents\RRCA\CrewChiefV4\AiTeam\Logs` |
| Runtime data and sounds | `%LOCALAPPDATA%\RobertsCrewChiefAdvanced` and `…\Sounds` |
| Sara's spotter pack | `…\Sounds\voice\spotter_Sara` |
| RRCA window (language, cache) | `%LOCALAPPDATA%\RCCA\WebView2` |
| .NET settings | `%LOCALAPPDATA%\Britton_IT_Ltd\…\user.config` |
| Keys | `%APPDATA%\RobertsCrewChiefAdvanced\api_key.bin` and `elevenlabs_key.bin` |
| Prepared voice clips | `%APPDATA%\RobertsCrewChiefAdvanced\stimmen-cache` |
| Driver memory, when enabled | `Documents\RRCA\Fahrergedaechtnis` |
| Diagnostics recorder (on by default, can be switched off) | `Documents\CrewChief20\RCCA-LiveDiagnostics` |
| Usage overview (ElevenLabs, OpenRouter) | `Documents\CrewChief20\RCCA-LiveDiagnostics\Verbrauch\verbrauch.csv` |

The diagnostics recorder is limited to 128 MB per recording and 512 MB in total. It never stores keys or microphone recordings, but it can contain names and radio texts, so check it before you share it.

### Your own radio lines

Ben's and Mik's fixed radio lines sit beside the EXE, one file per radio language: `Rennfunk.de.json`, `Rennfunk.en.json` and `Rennfunk.es.json`. You can edit single groups while RRCA is closed, with 1 to 16 versions per group. Placeholders such as `{position}` or `{opponent}` must stay. If a file is invalid or larger than 64 KB, the built-in lines apply, and the radio test under **Team & voices** → **Preview radio while stopped** tells you so. An update overwrites these files, so back up your own changes first.

### Build it yourself

With Visual Studio 2022 or the Build Tools:

```
msbuild CrewChiefV4/CrewChiefV4.csproj -restore -p:Configuration=Release
./build/package.ps1 -OutDir dist/RRCA -PublicDistribution
```

## 13. Licence and thanks

Unofficial extension: RRCA is built on Crew Chief V4 by Britton IT Ltd and, like Crew Chief, is released under the [MIT licence](LICENSE). Many thanks to the Crew Chief team for this foundation. RRCA is not a product of the Crew Chief team and is not supported by them. Crew Chief's sound packs have their own rights and are not included. Third-party components: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md), [NOTICES_EN.md](NOTICES_EN.md).

A project by Robert and Joshua Gerke.

## 14. Version history

Changes in earlier test versions, newest first. What is new in Alpha 0.56 is at the top of this page.

### Alpha 0.54: positions at once, facts checked as they are spoken, less radio

- **Lost and gained places always reach you.** A position change now goes ahead of backmarkers, technical reports and lap times. If you did not hear it because Sara cut in or the call expired, it comes again after five seconds with your current place. At Mantorp and Daytona (21 Dec) lost places came up to 40 s late or not at all, and at Mantorp (23 Dec) “P9” was cut off after 0.01 s.
- **Facts checked right before speaking.** Seconds to a backmarker, gaps, best laps and sector comparisons are measured again at the moment of the call. If you are already past the backmarker, the call is dropped. An outlier in one sector (“2.8 seconds in sector 1”) or a best lap that does not fit is no longer spoken, and a struck lap never counts as your best.
- **Less radio, your own battle first.** In the races of 21 Dec the crew talked for 37 to 47 % of the time. There is now a cap for side topics, combined reports are shorter, and in a close fight you only get gaps. The gap to the car ahead and behind no longer waits for a break in the battle. Pit stops and retirements across the field stay, and the three fastest top speeds come in one sentence.
- **More variety.** New wordings for tyre and brake temperatures, damage, sectors, backmarkers, top speed and the half-time summary, in German, English and Spanish. “In your class” is no longer attached to every sentence.
- **Last lap and finish.** “Last lap!” and “Chequered flag!” come once more in short form if they were cut off. The finish call and Ben's race debrief no longer repeat each other.
- **A more natural stand-in voice.** When your ElevenLabs credits run out or the service cannot be reached, the crew first uses an OpenRouter voice (measured 0.4 to 1.1 s to the finished sentence) and only then the Windows voice. This uses your existing OpenRouter key and costs a small fee there.

### Alpha 0.53.8: RaceRoom, AMS2 and LMU – the finish call always comes, correct lap validity, a calmer radio

- **Finish call and race debrief always come.** At LMU Barcelona (20 Dec) the session end deleted the finish call that was already queued, and the crew went silent. Crew messages now survive the session end, and dropped messages no longer block Ben's debrief.
- **LMU lap validity is right.** A lap that LMU gives a time for counts. Track limit warnings alone no longer strike a lap. Your best lap 1:44.872 was called “not counted”, and the debrief counted 9 invalid laps instead of 6.
- **Less track limit and fuel talk in LMU.** Mik reports track limit points only at each full point and before a penalty, not every step, and no longer twice. When fuel and energy both last to the flag, you get one short sentence instead of a long comparison.
- **Right positions at the start.** No “we dropped back” call in the first 20 s after green; the baseline is your grid slot. The LMU qualifying result waits until the position is final. The greeting names your grid slot only once it is right after the session change (RaceRoom Watkins Glen: “grid 20” instead of 23).
- **No wrong numbers.** No race length from the LMU garage timer (“a 1 minutes race”), no gap longer than a lap time (“155 seconds ahead”), damage time loss only from laps that match.
- **Last lap on time.** The last-lap call waits a moment at the line for the sim's lap counter instead of coming 65 s late (RaceRoom Red Bull Ring).
- **Fewer repeats.** Overall best laps of other classes (LMP2 for a GT3 driver) stay off the radio, and so do class bests in the standing-start lap or by hundredths. Mik says a struck lap only once. No “you've got company” while the car behind is falling back, and no “car stopped behind you” for a car you were already warned about ahead.
- **Also since Alpha 0.53:** the best-lap reference (time, fuel, weather) comes in practice and qualifying together with the greeting in the pits, when your ElevenLabs credits run out the crew carries on with the Windows voice in your radio language, and iRacing names opponents' pit stops.

### Alpha 0.53: Real time on the radio – your battle first, no stale gaps, faster wording

- **Your battle first.** Position gained, position lost and pressure from behind now come right after hazards and the last-lap call, ahead of time left, field news and analysis. In the races from 2 to 7 Dec these calls waited 5.7 s on average and sometimes more than 20 s (AMS2: “Jesus Castro is through” came 26 s late).
- **Defending without waiting.** The warning that someone is closing from behind no longer waits for the “tension” to drop, because the tension is the battle itself. Side by side, the crew still stays quiet. Sector comparisons and analysis stay at one per lap, so a long duel does not turn into chatter.
- **No more stale gaps.** A gap report that has waited longer than 8 s is rebuilt with fresh numbers before it is spoken. Other gap calls older than 12 s are dropped. At LMU Paul Ricard, “1.3 seconds behind” was still spoken 53 s after it was measured.
- **Faster wording.** For position changes and pressure from behind, the AI wording gets at most 1.5 s and no longer thinks at length. If that is not enough, a fixed line from many variants goes out at once.
- **Bigger phrase cache.** Fixed sentences without numbers up to about 110 characters, such as track limit warnings, are stored and cost ElevenLabs credits only the first time. The cache holds 6000 sentences. The warning below 10 % of your remaining credits stays.
- **“What time is it?”** The crew now knows the time on your PC.

### Alpha 0.52: iRacing race-ready – debrief at the flag, clean penalty calls and a cost overview

- **Debrief at the flag, not a lap early.** At iRacing Le Mans (09.12.) Ben summed up the race on your last lap, because iRacing counts the leader's lap late at the flag. Now a car only counts as finished when it really crossed the line, and position calls stop once the leader has the flag.
- **Your qualifying lap counts.** In Lone Qualify the clean 1:31.666 was called "no timed lap". RRCA now reads the line crossing from your own telemetry, the debrief names your time, and after the last allowed lap there is no "one more lap".
- **Top speed from your speedometer.** Top speed calls and debriefs use your real speedometer value (Suzuka ~236 km/h instead of 270s). Driver names with accents are spelled correctly, and iRacing's duplicate digit ("Matos3") is dropped.
- **Penalties in one clear sentence.** A slow-down penalty comes with a short instruction instead of a broken sentence. No "penalty served" in practice or when the session changes.
- **One greeting, fewer clock calls.** Only one greeting per session. Time remaining comes at most about every three minutes, whichever call it is in.
- **Your question comes first.** While you wait for an answer, quiet calls hold back. Questions about the fastest time use the live timesheet. A call that was cut off is not repeated once the same crew member has moved on.
- **Cost overview.** RRCA counts ElevenLabs characters and credits and OpenRouter tokens and cost per session. The Team & voices page shows today, this month and the characters left on your ElevenLabs plan until the reset, with a warning below 10 %. Every session is listed in `Documents\CrewChief20\RCCA-LiveDiagnostics\Verbrauch\verbrauch.csv`. Short fixed calls without numbers ("Green, green, green!", "Box, box") are stored and cost credits only once.
- **Crew Chief 4.19.6 for iRacing 2027 Season 1.** New tracks and the new Lamborghini GT3, the renamed telemetry setting (`irsdkLogAllCar`) and the official pace car speed. The Crew Chief updater no longer offers to replace RRCA.
- **Diagnostics on by default.** The local diagnostics recorder starts with RRCA so every race has a radio balance. Switch it off in RRCA and it stays off. Telemetry reports are also written after the race, and say "unknown" if iRacing did not record the other cars.
- **Radio language "automatic" follows Windows.** The crew speaks your Windows language again (German, English or Spanish).

### Alpha 0.50: iRacing Focus – a real race debrief, bringing it home at the incident limit, and telemetry reports

- **A real race debrief at the end.** In iRacing, qualifying and the race share one session ID, so after the race at Suzuka (06.12.) the crew repeated the old qualifying debrief three times. RRCA now detects the finish itself and Ben sums up the race. The qualifying debrief names the right position even when the timesheet is already empty.
- **Bring it home instead of attacking.** From 80 % of the incident limit, or when the car ahead can no longer be caught by the flag, the crew says "bring it home" instead of "next target". The final warning before disqualification comes first, says "disqualified" instead of "kicked from the server" and is not called twice.
- **"Limiter on!" and "too close".** If the pit limiter is on out on track, Sara warns at once; if it was only a short slip, Mik tells you afterwards where it happened. If you follow closer than about 10 m in a race and a braking zone is coming, Sara says "leave a gap".
- **Damage with a sense of proportion.** A mandatory repair no longer means "not raceworthy, box". The finding comes once and no longer inside the weather report, and the time loss only counts clean laps. No "past without contact" praise after a contact, and one verdict per move.
- **Top speed per lap with the tow.** After one third and two thirds of the race the crew compares top speeds, with your value in free air and in the tow. On request it compares lap against lap.
- **Telemetry report after every iRacing session.** From the .ibt file RRCA writes a report to Documents\RRCA\Telemetrie-Auswertung: lap times, sectors, ideal lap, top speed with a tow flag, incidents with location and gap to the car ahead, limiter on track. iRacing must be recording telemetry.
- **Smaller fixes.** No traction control tips for cars without TC, no flag or pit calls after the chequered flag, no false temperature jump at the session change, start verdict on the net result only.

### Alpha 0.49: No ghost cars at start/finish

- **No more "stopped car" on the finish line.** Drivers who are in the garage, were towed or lost their connection no longer have a track position for the crew. At iRacing Road America (06.12.) two drivers who never started sat on the finish line for the crew, and Sara said "the stopped car is still there" every lap. This applies in all sims: garage spots (RaceRoom), the pit lane, the pit box and a parked safety car or pace car are never a hazard. Real incidents up to 200 m ahead are still called.
- **Right position in the qualifying debrief.** If the times were already cleared when the race session loaded, the crew said "P1" although you were eighth. Now it names the position from the sim, or only your time.
- **Drivers who did not start are named.** If a driver stays in the garage, Ben says shortly after the start who is missing and how many cars are really in the race.
- **Fuel in sprints without number lists.** If the tank lasts more than twice to the finish, the crew only says fuel is no issue, instead of "good for 78 laps" in a 15-minute race. Otherwise it gives the range in whole laps.

### Alpha 0.48: Lapping, penalties and damage called cleanly

- **Early warning before you are lapped.** When a car of your class that is a lap ahead comes up from behind, Sara says so a few seconds before the blue flag, with name and gap. If it is the leader, she says exactly that. This also works with "spotter off", and the blue flag afterwards does not repeat it. Rob's wish after the LMU race at Paul Ricard (05.12.).
- **No false "last lap" in timed races.** If the leader reaches the line just before or after the clock runs out, it is open whether another lap follows. The crew then does not call the last lap. After the leader takes the flag, your current lap is the last. The pace for the projection comes from clean laps, not pit laps.
- **No damage that stays after the repair.** In LMU the crew kept saying "aero heavily damaged" after the pit stop because the game keeps the biggest impact of the session. With no dents and no detached parts the bodywork now counts as fine. The same damage comes at most every 5 minutes, and routine reports no longer add pit advice.
- **Penalties without duplicates.** If the penalty first arrives without its type and race control names it seconds later, the crew only says the one with the type. "Penalty still open" no longer comes right after serving it. A drive-through gets no repair pep talk and does not count as a pit stop in the debrief.
- **Right tone for position gains.** If you move up because the car ahead pits, Ben does not praise an overtake. "Took the place back" only comes while you still hold the place.
- **Names the same everywhere.** Field calls and the end-of-race debrief now clean driver names the same way as the rest of the radio.

### Alpha 0.47: Quiet at the start

- **Everything important before the start.** Before the race Ben checks in briefly and then says what matters: track and distance ("race, 15 minutes" or "12 laps"), grid slot, weather and the fuel strategy from practice and qualifying ("Fuel from practice: enough to the finish"). Without practice data he says nothing about strategy instead of guessing. There is only one call during the formation.
- **At green only a short start call.** "Green, go!", "Green, green, green!", "Go, go, go!" and three more, also in German and Spanish. No name, no advice. If the greeting is still running, the start call cuts it. If it can't play within 4 s of green, it is dropped. Crew Chief detects green; the crew says its call, never both together. If you keep Crew Chief's own voice on, only Crew Chief says green.
- **Quiet after the start.** Until the field has settled, only the spotter, hazards ahead, flags, damage and important warnings come through. An accident behind you and the fuel projection wait until the start phase is over. At RaceRoom Silverstone the fuel warning came 11 s after green, projected from a few hundred metres.
- **Radio balance for the whole race.** If the sim still reported "finished" from the previous session while loading, 0.46 wrote the report shortly after the start. The finish now only counts after a green phase has been driven.
- **Practice without false calls.** No practice debrief when you get in the car before driving (iRacing reported 0 time left). A long halt in the pits during practice, for repairs or setup, is no longer announced as a measured pit stop.

### Alpha 0.46: Sara only looks ahead

- **Hazards only up to 200 m ahead, in every sim.** Sara calls spins, stopped and slow cars as soon as they are within 200 m in front of you. She no longer calls what happens behind you, including fast traffic from behind. This is Rob's decision after the test races.
- **Slow cars are back, but only real ones.** A car is slow if it runs below half the speed the field drives at that exact spot for 1.5 s, or if Crew Chief itself reports it as stranded. Braking for a corner is no hazard. Replayed with real races: at Imola (30 Nov) none of 20 false "slow car" calls remain, at Buenos Aires (4 Dec) crash warnings come earlier than in 0.45.
- **Pit lane and pit stops are never a hazard.** Sara does not call cars with a pit status or inside the pit zone, which RRCA learns itself in each session, also when you drive past the pit lane.
- **Hazards come before data, also in qualifying.** A stopped car ahead is no longer pushed back by Mik's or Ben's report.
- **No gap twice.** If the crew has just said a gap, it does not repeat it for 20 s.
- **Best laps bundled.** A new fastest lap by the same rival is only called if it is at least 0.3 s faster than the one last called.
- **Technical warnings wait at most 10 s.** Tyres too hot, dirty tyres, flat spot and engine come after 10 s even in a battle, but never side by side and not in corners or braking zones.
- **Off-track also in AMS2.** If the sim gives no surface, RRCA detects three wheels off the track from the car's dynamics.
- **Race end and debrief.** No "last lap" in timed races while the clock still allows another lap. Your finishing place counts from your own finish line, and the debrief uses it. If you drop three or more places at the start, the crew says so even in the start phase.
- **Realistic spotter mode never mutes Sara.** It only changes the style: short "left", "right", "clear".
- **Corner watch and rival tyre age.** The crew can tell you once when you reach a corner you choose, and knows how many laps old a rival's tyres are since their stop. In AMS2 your pit stop count no longer falls back to 0. Thanks to flaviorodrigo.
- **Radio report after every race.** With the diagnostics recorder on, 3 minutes after the finish a report is saved under `RCCA-LiveDiagnostics\Funkbilanz`: what each voice said, what each rule held back and which signals the sim provides, for example "fuel usage off in the game".

### Alpha 0.44: Clean packages in all three languages

- **Your own radio lines in every radio language.** `Rennfunk.de.json`, `Rennfunk.en.json` and `Rennfunk.es.json` now sit beside the EXE. Until now the English and Spanish files were missing from the package, and the app pointed you to the German one. If a file is invalid, the radio test now flags it for every radio language, and the built-in lines apply.
- **Corner comparison with rivals.** Ask about a rival and the crew knows in which corner you are faster or slower, with corner time plus entry and exit speed. Thanks to flaviorodrigo.
- **Guides brought up to date.** The illustrated PDFs in German, English and Spanish carry the 0.44 version and date and have a new page "New since Alpha 0.32". Until now they still said Alpha 0.32.
- **Assetto Corsa EVO without leftovers.** RRCA reads AC EVO directly through its shared memory. The bundled Python app from Assetto Corsa 1 was never used and is gone. The old plugin installer no longer writes anything into the AC EVO folder either.

### Alpha 0.43: Only what's proven goes on the radio

- **Sara only warns about confirmed hazards.** A car stopped or crawling across several fresh frames, a car Crew Chief itself reports as stranded, or a spin. Being a bit slower is no longer a hazard; that caused the false "slow car" calls. A yellow only names a driver who is a hazard themselves.
- **"Spotter off" only switches off left, right and clear.** Traffic, hazards within 200 m, yellows, the safety car and all race calls keep coming. Sara's confirmation now says so.
- **Fuel and time at the race start.** Before the first race lap a fixed calculator uses the qualifying time for the same track and car, says so, and checks that the amount fits in the tank.
- **The last lap is heard.** The radio remembers what was really played, cut off or dropped. Only a real hazard may cut off "last lap", and then it comes again straight away in short form.
- **Best lap on the first flying lap.** If the first counted race lap is already the fastest in class, Mik calls it.
- **The race debrief always comes.** After the finish it no longer waits for a calm moment, and it retries if it gets lost. Ask for the summary and Ben repeats it at once.
- **No pace comparison from a crash lap.** The lap average against a rival only counts three even laps and is not repeated with the same laps.
- **Tyres only with a reading.** Every tyre call says whether the value is current or old. No "overheating" from old values.
- **AMS2: the pit exit is not a lap.** If the pits are just before the line, leaving them no longer starts a timed lap.
- **Final push only in the last third**, no praise after losing a place, and a faster driver who has left the session is named in the times. The start position answer and the status call use the same source.

### Alpha 0.42 "Funkfeuer": the big language update

- **Much more variety, in all three languages.** About 700 new wordings per language, over 2,000 new sentences in total. Every call now has 6 to 8 wordings, frequent calls 8. Detection is exactly what Crew Chief already detects, only the words are new.
- **Random with memory.** The crew picks each wording at random and avoids the ones heard most recently. Many calls used to run in a fixed order. Fresh numbers just before speaking keep the chosen wording.
- **Sara's flags.** Every flag has eight short wordings, yellow stays at three words or fewer. The most repeated lines in the logs from 13 to 28 Nov (yellow, yellow clear, incident ahead, time left) no longer repeat word for word.
- **Podium that builds up.** P3 has its own celebration lines, P2 more emotion, the win the full joy with twelve wordings. Plus new lines for class win, comeback drive and chequered flag.
- **Start and greeting.** Ten start lines, eight for the formation, eight motivation lines in the greeting for practice, qualifying and race, and eight openings in the menu briefing.
- **Race debrief and mid-race summary.** The post-race debrief has eight openings, eight duel and overtake stories and eight closing lines each for good and tough races. The mid-race summary has eight closing lines per mood and more gap lines.
- **Routine and warnings.** Time left, laps, last lap, weather, pace, standing, stint, pit limit, spins, slow cars, traffic from behind, backmarkers, incident points, penalties, damage, strategy and car systems have 6 to 8 wordings.

### Alpha 0.41: iRacing in focus, Sara in real time up to 200 metres

- **Sara reports hazards up to 200 m ahead and behind, but instantly.** Spins, stopped and slow cars come right away, usually in under a second, behind you too. The far warning up to 1000 m is gone. Sara judges "slow" against the usual speed at exactly that spot, so a pack braking together is no longer a spin. In iRacing the "off track" flag counts as well. A stall at the start is called 2 s after you get going.
- **iRacing damage in detail.** iRacing has no per-part values, so Mik reports mandatory or optional repair, the force of the hit in g and whether it was a wall or a car. In the box he gives the repair time and the fast repairs left. After a hit he measures how much time you lose per lap and says whether the repair is worth it before the end. If you're down on top speed, he says that too. After green, damage was previously not reported at all.
- **iRacing tyres.** iRacing only measures tyres when you stop in the box. That's when Mik gives the tyre picture: front and rear averages, a notable inside/middle/outside spread with what it suggests (pressure, camber) and the most worn tyre. Asked later, the crew gives these values as "from the last stop", never as current.
- **iRacing pit stops.** Entering the pits, Mik confirms the service you set (tyres, litres, fast repair). If you stop in the wrong spot, he says "too far forward" and the like.
- **Incident points and warnings by thirds.** With a limit, warnings come at one third, two thirds and shortly before the penalty: "Rob, you can't afford much more now …". Without a limit, a hint follows each third of the race, track limits included, but only if something was added.
- **Pit limiter reminder only when you drive off.** Not when joining, not while standing in the box.
- **Less repetition.** Greeting once, meatball and black flag once, a spin once, only the newest rival best lap. Ben no longer repeats Mik's incident points. After a disqualification only the call itself and the summary.
- **Correct numbers.**
  - Place and gap are in your class, also in multiclass fields.
  - No more "P1000" and no "1000 cars" in the field.
  - Qualifying rank only from a complete timesheet.
  - A lap-one incident lap is no reference.
  - Track temperature is measured only, and track names come without suffixes.
  - Deleted laps count in the summary.
- **Fuel.** Practice and qualifying consumption is the starting value for the race. Projection starts only after half a lap, and garage refuelling no longer counts as consumption.
- **Diagnostics.** The capture keeps running after 128 MB. Dropped warnings appear in the conversation log, and every hazard call shows since when the car looked suspicious.

### Alpha 0.40: Sara starts in English and Spanish too

- **Sara's voice in EN and ES.** With English or Spanish radio, RRCA got stuck at "Sara's selected voice is prepared but not loaded in the audio engine", even after a restart. The startup check now knows the language of Sara's pack. Thanks to kamil-malinski for the report and the fix.

### Alpha 0.39: bug fixes after the RaceRoom race at Hockenheim

- **Your best lap as the reference.** When you head out in practice or qualifying, Ben names your absolute best lap for this car and track, with the fuel on board, track and air temperature: "Rob, your absolute best on this track so far is a … That's your reference." Four alternating wordings. If you are on the radio, the call waits for up to two minutes, otherwise it comes the next time you head out.
- **Best lap database for RaceRoom.** RaceRoom does not report a car name, so the database stayed empty there. The sim's car model now serves as the key.
- **Correct grid position.** The place on the starting grid counts, not the first value when the session is created. "Lost two places since the start" with an unchanged position is gone.
- **Ben does not twist the meaning.** A freely worded call may not reverse the direction ("dropping back" instead of "closing"), invent a cause (such as a puncture), cheer when you lose a place or claim "you're quicker" without evidence. Otherwise the fixed sentence is used.
- **Correct comparison in practice.** Ben compares other drivers' best laps with your best lap of today, including the hotlap before.
- **Defending from behind gets through.** "… is closing" waits longer for a free radio and ranks higher. Whether the gap still holds is checked when it is spoken.
- **The first top speed comparison arrives.** If it expires unheard, it is set up again with fresh values.
- **No more "he'll make room"** for other-class traffic, nobody knows that in advance.

### Alpha 0.38: bug fixes after the LMU race at Algarve

- **Sara comes first.** Yellow flags, accidents, stopped and slow cars cut Ben and Mik off at once. She only cuts an answer to your question for a real hazard.
- **Two tiers for all calls.** Important calls come at once, everything else queues and comes as soon as the radio is free. Time spent waiting behind running radio does not count as age, and a call is only dropped when its content is really out of date.
- **Yellow with names**: "Yellow, there's an accident ahead", "Yellow, a car is stopped ahead" or "Yellow, a slow car ahead", each with the driver's name. Sara no longer reports other drivers' contacts that have no consequences.
- **Retirements** are reported by Sara under yellow too.
- **Sector bests in the race** are compared by Ben with the sector of the fastest lap in your class, with the name. Implausible gains from the start lap are dropped.
- **Top speed really comes twice.** If the call is lost, it comes back later. Only cars that are still running and have a name are named.
- **Ben's big summary**: once in races up to 30 minutes, twice up to 60 minutes, three times in longer races.
- **The fights stay the core**: car ahead, car behind, gap to the leader and best lap comparisons come as before.

### Alpha 0.37: best laps, top speed and clear roles

- **Every best lap in the field is called**, with the name and the gap to your best, in practice, qualifying and the race, also on the start lap and the last lap. The call waits for a gap on the radio and only lapses once someone is faster. If you have no counted race lap yet, Ben compares with your best today or your last lap.
- **Top speed twice per race**: in the first third and the last quarter Ben names the three fastest on the straight and your figure with your rank.
- **Your best counts when the sim counts it.** If RaceRoom takes a lap as your best that Crew Chief marks as invalid, the call still comes.
- **Ben answers everything general**: race situation, gaps, time left, best laps, strategy. Mik only calls fuel, consumption, tyres, technical topics and damage, short and without discussion.
- **Fuel in practice at once**: a first estimate after a few hundred metres, then the consumption of the first full lap, even if that lap was deleted. If you ask how much fuel a race duration needs, the crew works it out in litres.
- **Sector bests in practice and qualifying** come at once and short, with brief praise for your fastest lap.
- **Race control for all sims**: Ben comments warnings and penalties in his own words, with names.
- **Backmarkers** are only called when you are really catching them, not at a constant gap.
- **Before the start** the crew no longer thinks the race is over, and it gives the time left as the current value.

### Alpha 0.36: bug fixes

- **Correct class in multiclass races** (LMU, AMS2, iRacing). The race summary names the winner of your class instead of the overall winner. Class position and the class top speed are right.
- **FCY and red flag in LMU.** Under FCY or a race stoppage, half the field no longer counts as "slow" or "stopped".
- **Fuel sources named honestly.** If you ask how much fuel a distance needs without giving a figure, the crew says where the consumption comes from: measured, projected, or estimated from practice and qualifying. Only your own figure is called "your figure".
- **Ben does not change numbers.** A freely worded battle call can no longer turn "12 seconds" into "2 seconds".
- **No name gets lost.** If Sara's combined call for pit stops or retirements does not get through, the names come again. With very many calls the least important one is dropped first, never a retirement.
- **Diagnostics.** The answer time to your questions now measures only the answer itself, not another call in between.

### Alpha 0.35: the crew calls the radio by the situation

- **No more radio levels.** Ben, Mik and Sara decide themselves when information comes: events at once, the cars ahead and behind most often, technical reports when there is room.
- **Spotter by radio.** "Spotter on" and "spotter off" work at once and last until restart, also when qualifying turns into the race.
- **Nothing gets lost.** A call you never heard does not count as said and comes on the next attempt. Tyres and car condition no longer vanish with a dropped report.
- **Sector bests in the race**, even in the middle of a battle.
- **More honest calls.** "Closing in" only when the car behind really gets closer; "took it back" only after a real lost place. In the race a faster lap is your "best race lap", and the start lap is no longer the benchmark.
- **Lap calls first.** "Two laps to go" and "last lap" come before the lap time.
- **Mik takes notes on request** ("write that down").
- **Stable.** A quick stop and restart between qualifying and the race no longer crashes Crew Chief, and the spotter mode is saved.

### Alpha 0.32: the crew lives the race

Ben comments on overtakes and battles with feeling and with the history of the duel, differently every time (if the AI line does not arrive within 2.5 seconds he uses the fixed sentence). Sara reports pit stops, retirements and disqualifications across the whole grid, several in one sentence, and spins and crashes behind you. In timed races Ben calls the time left at 15, 10, 5 and 2 minutes with your position. After the flag Mik also names your pit stops.
