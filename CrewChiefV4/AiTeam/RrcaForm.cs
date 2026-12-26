using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CrewChiefV4.GameState;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CrewChiefV4.AiTeam
{
    /// <summary>
    /// Neue Oberfläche nach Robs Designentwurf (AiTeam/ui), dargestellt per WebView2.
    /// Die Seite schickt Befehle, das Fenster speichert sie wie das alte KI-Team-Fenster und liefert
    /// bei Änderungen Live-Daten in einem Intervall von 200 Millisekunden. Das alte Fenster bleibt über "Altes Fenster" erreichbar.
    /// </summary>
    public sealed class RrcaForm : Form
    {
        private static RrcaForm open;
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");
        private static readonly string[] MemberIds = { "ben", "mik", "sara" };

        private readonly WebView2 web = new WebView2 { Dock = DockStyle.Fill };
        private const string PageAddress = "https://rrca.app/rrca.html";
        private readonly System.Windows.Forms.Timer live = new System.Windows.Forms.Timer { Interval = 200 };
        private ulong navigationId;
        private int pageGeneration;
        private bool navigationSucceeded, bridgeReady;
        private JObject lastLive;
        private readonly AiTeamService service = AiTeamService.Instance;
        private bool saraPackCurrent;
        private DateTime saraPackCheckedUtc = DateTime.MinValue;

        public static bool IsOpen { get { return open != null && !open.IsDisposed; } }

        public static void ShowSingle(IWin32Window owner)
        {
            if (open == null || open.IsDisposed)
            {
                // Crew Chief selbst ist nicht DPI-fähig, Windows vergrößert seine Fenster als Bild (unscharf).
                // Das RRCA-Fenster wird deshalb als eigenes Per-Monitor-DPI-Fenster angelegt; WebView2 rendert dann scharf.
                IntPtr previous = SetDpiContext(DpiAwarenessPerMonitorV2);
                try
                {
                    open = new RrcaForm();
                    // ohne Besitzer: sonst verschwindet RRCA, sobald das Crew-Chief-Fenster minimiert ist
                    open.Show();
                }
                finally
                {
                    if (previous != IntPtr.Zero) SetDpiContext(previous);
                }
            }
            else
            {
                if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
                open.Activate();
            }
        }

        private static readonly IntPtr DpiAwarenessPerMonitorV2 = new IntPtr(-4);
        private const int WmDpiChanged = 0x02E0;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        // DeviceDpi meldet im nicht DPI-fähigen Crew-Chief-Prozess immer 96, deshalb direkt beim Fenster fragen
        private uint WindowDpi()
        {
            try { uint dpi = GetDpiForWindow(((Control)this).Handle); return dpi == 0 ? 96 : dpi; }
            catch (EntryPointNotFoundException) { return 96; }
        }

        // Gibt den vorherigen Kontext zurück; auf Windows-Versionen ohne diese Funktion bleibt alles beim Alten
        private static IntPtr SetDpiContext(IntPtr context)
        {
            try { return SetThreadDpiAwarenessContext(context); }
            catch (EntryPointNotFoundException) { return IntPtr.Zero; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Fenstergröße war für 100 % gedacht; im DPI-fähigen Fenster gelten echte Pixel
            float scale = WindowDpi() / 96f;
            if (scale > 1.01f)
            {
                var area = Screen.FromHandle(((Control)this).Handle).WorkingArea;
                int w = Math.Min((int)(1180 * scale), area.Width), h = Math.Min((int)(900 * scale), area.Height);
                Bounds = new System.Drawing.Rectangle(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, w, h);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmDpiChanged)
            {
                // Beim Wechsel auf einen Monitor mit anderer Skalierung die von Windows vorgeschlagene Größe übernehmen
                var r = (NativeRect)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(NativeRect));
                Bounds = new System.Drawing.Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            }
            base.WndProc(ref m);
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        private RrcaForm()
        {
            Text = "RRCA – Rob's Race Crew Advanced";
            Width = 1180;
            Height = 900;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = System.Drawing.Color.FromArgb(11, 14, 16);
            try { Icon = MainWindow.instance != null ? MainWindow.instance.Icon : null; } catch (Exception) { }
            Controls.Add(web);
            live.Tick += (s, e) => PushLive();
            service.StatusChanged += OnStatus;
            FormClosed += (s, e) => { live.Dispose(); service.StatusChanged -= OnStatus; ShowMainWindow(); };
            Load += async (s, e) => await InitAsync();
        }

        private async Task InitAsync()
        {
            string ui = Path.Combine(Path.GetDirectoryName(typeof(RrcaForm).Assembly.Location), "AiTeam", "ui");
            try
            {
                // Benutzerdaten nicht neben die exe legen, die kann schreibgeschützt liegen
                string data = DataFiles.IsolatedRoot == null ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RCCA", "WebView2") : Path.Combine(DataFiles.IsolatedRoot, "WebView2");
                var env = await CoreWebView2Environment.CreateAsync(null, data);
                if (IsDisposed || Disposing) return;
                await web.EnsureCoreWebView2Async(env);
                if (IsDisposed || Disposing) return;
                var core = web.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.SetVirtualHostNameToFolderMapping("rrca.app", ui, CoreWebView2HostResourceAccessKind.DenyCors);
                core.WebMessageReceived += OnMessage;
                core.NewWindowRequested += (s, e) => e.Handled = true;
                core.NavigationStarting += (s, e) =>
                {
                    if (!string.Equals(e.Uri, PageAddress, StringComparison.Ordinal)) { e.Cancel = true; return; }
                    navigationId = e.NavigationId;
                    Interlocked.Increment(ref pageGeneration);
                    navigationSucceeded = bridgeReady = false;
                    lastLive = null;
                    live.Stop();
                };
                core.NavigationCompleted += (s, e) =>
                {
                    if (e.NavigationId != navigationId || IsDisposed || Disposing) return;
                    if (!e.IsSuccess)
                    {
                        Log.Warning("RRCA WebView2 navigation failed: " + e.WebErrorStatus);
                        PostToUi(() => { OpenOld(); Close(); });
                        return;
                    }
                    navigationSucceeded = true;
                    Post(new JObject { ["type"] = "handshake", ["navigation"] = e.NavigationId.ToString(CultureInfo.InvariantCulture) });
                };
                core.Navigate(PageAddress);
            }
            catch (Exception e)
            {
                if (IsDisposed || Disposing) return;
                MessageBox.Show(this, "Die neue Oberfläche braucht die Microsoft-Edge-WebView2-Runtime (bei Windows 11 dabei). " +
                    "Es öffnet sich das bisherige Fenster.\n\n" + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                PostToUi(() => { OpenOld(); Close(); });
            }
        }

        private void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!navigationSucceeded || !string.Equals(e.Source, PageAddress, StringComparison.Ordinal)) return;
            JObject m;
            try { m = JObject.Parse(e.WebMessageAsJson); } catch (JsonException) { return; }
            string cmd = (string)m["cmd"];
            try
            {
                if (cmd == "ready")
                {
                    if (bridgeReady || (string)m["navigation"] != navigationId.ToString(CultureInfo.InvariantCulture)) return;
                    bridgeReady = true;
                }
                else if (!bridgeReady) return;
                Handle(cmd, m);
            }
            catch (Exception ex)
            {
                Notice("Fehler bei \"" + cmd + "\": " + ex.Message);
            }
        }

        private void Handle(string cmd, JObject m)
        {
            switch (cmd)
            {
                case "ready":
                    Post(BuildInit());
                    PushLive();
                    live.Start();
                    if (service.HasElevenLabsKey) LoadVoices(false);
                    CheckForUpdate();
                    break;
                case "installUpdate":
                    InstallUpdate((string)m["uiLanguage"]);
                    break;
                case "setRadioOutputMode":
                    int radioMode = (int?)m["mode"] ?? -1;
                    if (radioMode >= 0 && radioMode <= 2) RadioOutput.Set((RadioOutputMode)radioMode);
                    break;
                case "setAudioLevel":
                    SetAudioLevel((string)m["channel"], m["percent"], (bool?)m["persist"] ?? true);
                    break;
                case "testMikNumbers":
                    TestMikNumbers((bool?)m["spelled"] ?? false);
                    break;
                case "setMember":
                    service.SetMemberEnabled(Member((string)m["member"]), (bool)m["on"]);
                    break;
                case "saraOnly":
                    service.SetMemberEnabled(TeamMember.Ben, false);
                    service.SetMemberEnabled(TeamMember.Mik, false);
                    service.SetMemberEnabled(TeamMember.Sara, true);
                    Notice("Nur Sara ist aktiv. Ben und Mik sind ausgeschaltet.");
                    break;
                case "setVoice":
                    SaveVoice(Member((string)m["member"]), (string)m["id"]);
                    break;
                case "loadVoices":
                    LoadVoices(true);
                    break;
                case "testVoice":
                    TestVoice(Member((string)m["member"]));
                    break;
                case "testRacePhrase":
                    TestRacePhrase((string)m["situation"], (string)m["member"], (int?)m["variant"] ?? 0);
                    break;
                case "prepareVoices":
                    Notice("Bereite die Funkclips vor …");
                    Run(service.PrepareRadioVoicesAsync());
                    break;
                case "saraPack":
                    Notice("Erzeuge Saras deutsche Spotter-Ansagen, das dauert etwa eine Minute …");
                    Run(service.GenerateSaraSpotterPackAsync(step => { }).ContinueWith(t => { saraPackCheckedUtc = DateTime.MinValue; return t.Result; }));
                    break;
                case "testConnection":
                    Notice("Teste die Verbindung …");
                    Run(service.TestConnectionAsync());
                    break;
                case "ask":
                    Run(service.AskAsync((string)m["text"]).ContinueWith(t => t.Exception == null ? "Antwort: " + (t.Result ?? "(verworfen)") : "Fehler: " + t.Exception.GetBaseException().Message));
                    break;
                case "saveKey":
                    SaveKey((string)m["provider"], (string)m["key"]);
                    break;
                case "deleteKey":
                    AiSecretStore.Delete((string)m["provider"] == "elevenlabs" ? AiSecretStore.ElevenLabsPath : null);
                    Notice("Schlüssel gelöscht.");
                    Post(BuildInit());
                    break;
                case "setMicrophone":
                    SaveProperty("ai_team_microphone", (string)m["name"] ?? "");
                    Notice("Mikrofon gespeichert.");
                    break;
                case "setSpotterMode":
                    bool realistic = (bool)m["realistic"];
                    // LMU 24.11.: Die Auswahl zeigte „Normal“, gespeichert blieb „Realistisch“, weil SaveProperty bei laufendem
                    // Crew Chief nichts speichert. Der Spottermodus gilt laut Hilfe sofort, also auch während der Fahrt speichern.
                    UserSettings.GetUserSettings().setProperty("realistic_mode", realistic);
                    UserSettings.GetUserSettings().saveUserSettings();
                    if (UserSettings.GetUserSettings().getBoolean("realistic_mode") != realistic) { Post(BuildInit()); break; }
                    {
                        // Rob 04.12.: Sofort wirksam, Sara bleibt in beiden Modi an; Realistisch macht nur die Seitenansagen knapper.
                        SpotterMode.Switch(realistic);
                        Notice(realistic ? "Spottermodus Realistisch: Sara spottet knapp – links, rechts, frei, ohne wiederholtes „noch da“. Gilt sofort."
                            : "Spottermodus Normal: Sara spottet ausführlich – links, rechts, noch da, frei. Gilt sofort.");
                    }
                    break;
                case "setRadioEffect":
                    SaveProperty("enable_ai_team_radio_effect", (bool)m["on"]);
                    break;
                case "setRecorder":
                    LiveDiagnostics.Remember((bool)m["on"]);
                    if ((bool)m["on"]) Notice(LiveDiagnostics.Start()); else { LiveDiagnostics.Stop(); Notice("Diagnose gestoppt. Bleibt aus, bis du sie wieder einschaltest."); }
                    break;
                case "setProbe":
                    if ((bool)m["on"]) Notice(Probe.TelemetryProbe.Start()); else { Probe.TelemetryProbe.Stop(); Notice("Telemetrie-Messung gestoppt; Bericht wird geschrieben."); }
                    break;
                case "setRecords":
                    PersonalBestStore.Enabled = (bool)m["on"];
                    Notice(PersonalBestStore.Enabled ? "Bestzeiten-Datenbank eingeschaltet." : "Bestzeiten-Datenbank ausgeschaltet. Gespeicherte Zeiten bleiben erhalten.");
                    Post(RecordsState(new JObject { ["type"] = "records" }));
                    break;
                case "clearRecords":
                {
                    // Die Sicherheitsabfrage („Sicher alle Daten löschen?“) zeigt die Oberfläche vor diesem Befehl.
                    string game = (string)m["game"];
                    int removed = PersonalBestStore.Clear(string.IsNullOrWhiteSpace(game) ? null : game);
                    Notice(removed == 0 ? "Keine gespeicherten Bestzeiten gefunden." : string.IsNullOrWhiteSpace(game) ? "Alle Bestzeiten gelöscht." : "Bestzeiten gelöscht: " + game);
                    Post(RecordsState(new JObject { ["type"] = "records" }));
                    break;
                }
                case "openRecords":
                    Directory.CreateDirectory(PersonalBestStore.Folder);
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + PersonalBestStore.Folder + "\"");
                    break;
                case "openProbe":
                    Directory.CreateDirectory(Probe.TelemetryProbe.Folder);
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + Probe.TelemetryProbe.Folder + "\"");
                    break;
                case "setMemory":
                    service.SetPersistentMemory((bool)m["on"]);
                    break;
                case "openMemory":
                    Directory.CreateDirectory(DriverMemory.Folder);
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + DriverMemory.Folder + "\"");
                    break;
                case "openDiag":
                    Directory.CreateDirectory(LiveDiagnostics.DefaultFolder);
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + LiveDiagnostics.DefaultFolder + "\"");
                    break;
                case "openReadmeDe": OpenLocalNotice("README_DE.md"); break;
                case "openReadmeEn": OpenLocalNotice("README_EN.md"); break;
                case "openReadmeEs": OpenLocalNotice("README_ES.md"); break;
                case "openKofi": System.Diagnostics.Process.Start("https://ko-fi.com/robertscrewchiefadvanced"); break;
                case "openNotes":
                    string language = (string)m["uiLanguage"];
                    OpenLocalNotice(language == "es" ? "NOTICES_ES.md" : language == "en" ? "NOTICES_EN.md" : "HINWEISE_UND_DANK.md"); break;
                case "setSendNames":
                    SaveProperty("enable_ai_team_send_driver_names", (bool)m["on"]);
                    Post(BuildInit());
                    break;
                case "toggleRun":
                    // LMU 24.11.: Stopp und sofort Start im Cockpit startete einen zweiten Durchlauf, während der alte noch aufräumte.
                    // Der Startknopf im Hauptfenster ist bis zum Ende des Aufräumens gesperrt; das Cockpit hält sich jetzt daran.
                    if (MainWindow.instance != null && !MainWindow.instance.startApplicationButton.Enabled)
                    { Notice("Crew Chief stoppt oder startet noch. Bitte einen Moment warten."); Post(BuildInit()); break; }
                    if (MainWindow.instance != null) MainWindow.instance.startApplicationButton_Click(this, EventArgs.Empty);
                    break;
                case "setGame":
                    if (MainWindow.instance != null && !MainWindow.instance.IsAppRunning) MainWindow.instance.gameDefinitionList.Text = (string)m["name"];
                    break;
                case "setAutoDetect":
                    bool autoDetect = (bool)m["on"];
                    if (MainWindow.instance != null) MainWindow.instance.SetAutoDetectEnabled(autoDetect);
                    else
                    {
                        UserSettings.GetUserSettings().setProperty("enable_auto_detect", autoDetect);
                        UserSettings.GetUserSettings().saveUserSettings();
                    }
                    Notice(autoDetect ? "Spielerkennung ist sofort aktiv. Ein laufendes Spiel wird auch im Hintergrund erkannt." : "Spielerkennung ist ausgeschaltet. Die laufende Crew bleibt unverändert.");
                    PushLive();
                    break;
                case "fixVoices":
                    FixVoicesAndRestart();
                    break;
                case "openMain":
                    ShowMainWindow();
                    break;
                case "openOld":
                    OpenOld();
                    Post(BuildInit());
                    break;
                case "saveSettings":
                    SaveSettings((JObject)m["settings"], (JArray)m["topics"]);
                    break;
            }
        }

        /// <summary>Stellt alles so ein, dass nur Sara spottet, und startet neu, damit die Audioengine ihre Clips lädt.</summary>
        private void FixVoicesAndRestart()
        {
            if (MainWindow.instance != null && MainWindow.instance.IsAppRunning)
            {
                Notice("Crew Chief zuerst stoppen.");
                return;
            }
            var user = UserSettings.GetUserSettings();
            user.setProperty("spotter_name", SaraSpotterPack.SpotterName);
            user.setProperty("enable_spotter", true);
            user.setProperty("use_naudio", true);
            user.saveUserSettings();
            if (Utilities.RestartApp(app_restart: true))
            {
                // RestartApp launches with -multi; the caller must close the old host, not just this child window.
                if (MainWindow.instance != null) MainWindow.instance.Close();
                else Application.Exit();
            }
            else Notice("Gespeichert. Bitte Crew Chief einmal von Hand neu starten.");
        }

        private void OpenLocalNotice(string name)
        {
            // Only fixed, code-owned document names reach here; never accept a WebView path.
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name);
            if (File.Exists(path) && new FileInfo(path).Length<=512*1024)
                Post(new JObject {["type"]="document",["title"]=name,["text"]=File.ReadAllText(path)});
            else Notice("Dokument nicht im Paket gefunden: " + name);
        }

        private static void ShowMainWindow()
        {
            var main = MainWindow.instance;
            if (main == null || main.IsDisposed) return;
            if (main.WindowState == FormWindowState.Minimized) main.WindowState = FormWindowState.Normal;
            main.Show();
            main.Activate();
        }

        private void OpenOld()
        {
            using (var form = new AiTeamForm())
            {
                form.ShowDialog(this);
            }
        }

        private JObject BuildInit()
        {
            var s = service.Settings;
            var voices = new JObject();
            var roles = new JObject();
            foreach (string id in MemberIds)
            {
                voices[id] = s.ElevenLabsVoiceFor(Member(id));
                roles[id] = s.IsMemberEnabled(Member(id));
            }
            string[] mics = new string[0];
            try { mics = AiMicRecorder.AvailableDevices(); } catch (Exception) { }
            string openRouter = AiSecretStore.Load(), eleven = AiSecretStore.LoadElevenLabs();
            return new JObject
            {
                ["type"] = "init",
                ["version"] = Version(),
                ["games"] = new JArray(MainWindow.instance != null ? MainWindow.instance.gameDefinitionList.Items.Cast<object>().Select(g => g.ToString()) : Enumerable.Empty<string>()),
                ["audioLevels"] = AudioLevels(),
                ["autoDetect"] = UserSettings.GetUserSettings().getBoolean("enable_auto_detect"),
                ["roles"] = roles,
                ["voices"] = voices,
                ["microphones"] = new JArray(mics),
                ["microphone"] = s.Microphone ?? "",
                ["ptt"] = "Controller-Aktion „KI-Team anfunken“" + (string.IsNullOrEmpty(s.PttKey) ? "" : " oder Taste " + s.PttKey),
                ["radioEffect"] = s.RadioEffect,
                ["realisticMode"] = UserSettings.GetUserSettings().getBoolean("realistic_mode"),
                ["sendDriverNames"] = service.Settings.SendDriverNames,
                ["memoryEnabled"] = service.Settings.PersistentMemory,
                ["memoryStatus"] = DriverMemory.Status,
                ["memoryFolder"] = DriverMemory.Folder,
                ["recorder"] = LiveDiagnostics.Enabled,
                ["recorderStatus"] = "Diagnose: " + LiveDiagnostics.Status,
                ["probe"] = Probe.TelemetryProbe.Enabled,
                ["probeStatus"] = Probe.TelemetryProbe.Status,
                ["records"] = PersonalBestStore.Enabled,
                ["recordSims"] = RecordSims(),
                ["keys"] = new JObject
                {
                    ["openrouter"] = string.IsNullOrEmpty(openRouter) ? null : "hinterlegt " + AiSecretStore.Mask(openRouter),
                    ["elevenlabs"] = string.IsNullOrEmpty(eleven) ? null : "hinterlegt " + AiSecretStore.Mask(eleven),
                },
                ["settings"] = new JObject
                {
                    ["radioLanguage"] = s.RadioLanguageSetting,
                    ["fastModel"] = s.FastModel,
                    ["deepModel"] = s.DeepModel,
                    ["sttModel"] = s.SttModel,
                    ["ttsModel"] = s.ElevenLabsModel,
                    ["reasoning"] = s.ReasoningEffort,
                    ["express"] = s.Express ? "on" : "off",
                    ["callLimit"] = s.MaxCallsPerSession,
                    ["timeout"] = s.TimeoutSeconds,
                    ["driverName"] = s.DriverName,
                    ["driverNickname"] = s.DriverNickname,
                },
                ["topics"] = new JArray(AiRadioPreferences.Options.Select(o => new JObject
                {
                    ["id"] = o.Id,
                    ["label"] = o.Label,
                    ["hint"] = o.Hint,
                    ["minimum"] = o.Minimum,
                    ["recommendedSeconds"] = o.DefaultSeconds,
                    ["on"] = s.RadioPreferences[o.Id] > 0,
                    ["seconds"] = s.RadioPreferences[o.Id] > 0 ? s.RadioPreferences[o.Id] : o.DefaultSeconds,
                    ["minus"] = s.RadioPreferences.Minus(o.Id),
                    ["plus"] = s.RadioPreferences.Plus(o.Id),
                })),
            };
        }

        private void PushLive()
        {
            if (!bridgeReady) return;
            var gs = CrewChief.currentGameState;
            var now = DateTime.UtcNow;
            var tick = service.Memory.LastTickUtc;
            bool connected = gs != null && tick != DateTime.MinValue && now >= tick && now - tick < TimeSpan.FromSeconds(5);
            string source = GameDataConnectionStatus.SourceAt(now);
            var o = new JObject { ["radioOutputMode"] = (int)RadioOutput.Mode, ["type"] = "live", ["connected"] = connected, ["audioLevels"] = AudioLevels(), ["sendDriverNames"] = service.Settings.SendDriverNames,
                ["autoDetect"] = UserSettings.GetUserSettings().getBoolean("enable_auto_detect"),
                ["sourceStatus"] = !connected && source != null ? source + ": Datenquelle erreichbar" : null,
                ["sourceHint"] = "Noch keine gültigen Fahrdaten. Die Simulation kann im Menü, in der Garage oder pausiert sein.",
                ["telemetrySource"] = source,
                ["radioStatus"] = connected && now - tick <= TimeSpan.FromSeconds(1) && service.Settings.Enabled ?
                    service.LiveRadioStatus(gs, now) : null };
            if (MainWindow.instance != null)
            {
                o["running"] = MainWindow.instance.IsAppRunning;
                o["game"] = MainWindow.instance.gameDefinitionList.Text;
            }
            o["memoryEnabled"]=service.Settings.PersistentMemory;o["memoryStatus"]=DriverMemory.Status;o["memoryFolder"]=DriverMemory.Folder;
            if (connected)
            {
                var spotter = MainWindow.instance?.crewChief?.GetSpotterSnapshot() ?? SpotterSnapshot.None;
                o["saraSideStatus"] = !service.Settings.Enabled || !service.Settings.SaraEnabled ? "Sara: Seitenwarnungen aus" :
                    spotter.IsFresh(DateTime.UtcNow) ? "Sara: Seitenwarnungen aktiv" :
                    "Sara: Warte auf aktuelle Seitendaten";
                var s = gs.SessionData;
                o["game"] = CrewChief.gameDefinition != null ? CrewChief.gameDefinition.friendlyName : "";
                o["track"] = s.TrackDefinition != null ? s.TrackDefinition.name : "";
                o["session"] = SessionName(s.SessionType);
                o["driver"] = service.Settings.RadioName;
                o["carClass"] = gs.carClass != null ? gs.carClass.getClassIdentifier() : "";
                o["lastLap"] = s.LapTimePrevious > 0 ? LapTime(s.LapTimePrevious) : "";
                o["position"] = s.ClassPosition;
                o["cars"] = s.NumCarsInPlayerClass;
                o["timed"] = s.SessionHasFixedTime;
                if (s.SessionHasFixedTime)
                {
                    float left = Math.Max(0, s.SessionTimeRemaining);
                    o["lapValue"] = ((int)left / 60) + ":" + ((int)left % 60).ToString("00");
                    o["lapSub"] = "Runde " + (s.CompletedLaps + 1) + (s.SessionTimeRemaining <= 0 && s.SessionRunningTime > 60 ? " · Uhr abgelaufen" : "");
                }
                else
                {
                    o["lapValue"] = (s.CompletedLaps + 1) + (s.SessionNumberOfLaps > 0 ? " / " + s.SessionNumberOfLaps : "");
                    o["lapSub"] = s.SessionNumberOfLaps > 0 ? Math.Max(0, s.SessionLapsRemaining) + " Runden verbleibend" : "";
                }
                var ahead = RaceDataTools.Neighbour(gs, true);
                var behind = RaceDataTools.Neighbour(gs, false);
                var gapContext = new RaceDataContext {GameState=gs,Tracks=service.Tracks,NowUtc=DateTime.UtcNow,LastTelemetryUtc=tick};
                var front = RaceDataTools.ReadGap(gapContext, ahead, true);
                var rear = RaceDataTools.ReadGap(gapContext, behind, false);
                if (s.SessionType != SessionType.Race)
                {
                    var comparison = front.HasValue ? front : rear;
                    if (comparison.Kind == RaceGapKind.BestLapDifference)
                    {
                        o["gapValue"] = comparison.Seconds.ToString("0.000", De) + " s";
                        o["gapSub"] = "Bestzeitdifferenz zu " + Name(front.HasValue ? ahead : behind);
                    }
                }
                else if (rear.IsRaceGap && rear.Seconds > 0)
                {
                    o["gapValue"] = (rear.IsEstimated ? "≈ " : "+") + rear.Seconds.ToString("0.0", De) + " s";
                    o["gapSub"] = "auf " + Name(behind) + (rear.IsEstimated ? " · Näherung" : "") +
                        (front.IsRaceGap && front.Seconds > 0 ? " · vorne " + Name(ahead) + (front.IsEstimated ? " ungefähr " : " ") + front.Seconds.ToString("0.0", De) + " s" : "");
                }
                else if (front.IsRaceGap && front.Seconds > 0)
                {
                    o["gapValue"] = (front.IsEstimated ? "≈ " : "−") + front.Seconds.ToString("0.0", De) + " s";
                    o["gapSub"] = "auf " + Name(ahead) + " vor dir" + (front.IsEstimated ? " · Näherung" : "");
                }
            }

            var radio = service.Memory.GetRadio(TimeSpan.FromHours(3), now);
            var list = new JArray();
            foreach (var r in radio.Skip(Math.Max(0, radio.Count - 6)))
            {
                int colon = r.Text.IndexOf(": ", StringComparison.Ordinal);
                list.Add(new JObject
                {
                    ["time"] = r.TimeUtc.ToLocalTime().ToString("HH:mm"),
                    ["member"] = colon > 0 ? r.Text.Substring(0, colon) : "",
                    ["text"] = colon > 0 ? r.Text.Substring(colon + 2) : r.Text,
                });
            }
            o["radio"] = list;
            var last = radio.LastOrDefault();
            if (last != null && (now - last.TimeUtc).TotalSeconds < 6)
            {
                int colon = last.Text.IndexOf(": ", StringComparison.Ordinal);
                if (colon > 0) o["speaking"] = last.Text.Substring(0, colon).ToLowerInvariant();
            }
            var readiness = VoiceReadiness();
            o["voiceReadiness"] = new JObject { ["ready"] = readiness.Ready, ["reason"] = readiness.Reason, ["message"] = readiness.Message };
            o["warning"] = Warning(readiness);
            o["recorder"] = LiveDiagnostics.Enabled;
            o["recorderStatus"] = "Diagnose: " + LiveDiagnostics.Status;
            o["probe"] = Probe.TelemetryProbe.Enabled;
            o["probeStatus"] = Probe.TelemetryProbe.Status;
            // 0.52: Verbrauchskachel (ElevenLabs, OpenRouter), Abo-Stand höchstens alle 10 Minuten.
            try { CrewUsage.RefreshPlan(AiTeamService.Instance.ElevenLabsJson); o["usage"] = CrewUsage.UiState(DateTime.Now); } catch (Exception) { }
            try { IbtReport.ScanIfDue(DateTime.UtcNow); } catch (Exception) { } // A7: IBT-Berichte auch nach dem Rennen nachholen
            RecordsState(o);
            if (JToken.DeepEquals(lastLive, o)) return;
            lastLive = o;
            Post(o);
        }

        private CrewVoiceReadiness.Result VoiceReadiness()
        {
            var s = service.Settings;
            if (s.Enabled && s.SaraEnabled && (DateTime.UtcNow - saraPackCheckedUtc).TotalSeconds > 10)
            {
                saraPackCurrent = service.SaraSpotterPackCurrent;
                saraPackCheckedUtc = DateTime.UtcNow;
            }
            var user = UserSettings.GetUserSettings();
            return CrewVoiceReadiness.Evaluate(s, saraPackCurrent, user.getString("spotter_name"),
                NoisyCartesianCoordinateSpotter.LoadedCarLeftFolder, CrewVoiceReadiness.LoadedSaraVoiceKey, user.getBoolean("enable_spotter"), Audio.AudioPlayer.playWithNAudio);
        }

        /// <summary>Readiness includes the actually loaded local Sara identity, independently of cloud availability.</summary>
        private JToken Warning(CrewVoiceReadiness.Result readiness)
        {
            var s = service.Settings;
            if (!s.Enabled)
                return new JObject { ["text"] = "Das KI-Team ist in den Crew-Chief-Eigenschaften ausgeschaltet (\"KI-Team aktivieren\")." };
            if (!readiness.Ready)
            {
                var warning = new JObject { ["text"] = readiness.Message };
                if (readiness.Reason == "pack_missing_or_mismatched")
                { warning["cmd"] = "saraPack"; warning["button"] = "Sara-Clips vorbereiten"; }
                else if (readiness.Reason == "spotter_not_selected" || readiness.Reason == "restart_required" ||
                    readiness.Reason == "spotter_disabled" || readiness.Reason == "interruptible_audio_required")
                { warning["cmd"] = "fixVoices"; warning["button"] = "Beheben und neu starten"; }
                return warning;
            }
            // Prepared local Sara clips continue to work without either cloud key.
            if ((s.BenEnabled || s.MikEnabled) && !service.HasApiKey)
                return new JObject { ["text"] = "Der OpenRouter-Schlüssel fehlt. Ben und Mik können keine KI-Fragen beantworten; vorbereitete lokale Ansagen bleiben verfügbar.", ["cmd"] = "openKeys", ["button"] = "Schlüssel eintragen" };
            if ((s.BenEnabled || s.MikEnabled) && s.TtsProvider == AiTtsProvider.ELEVENLABS && !service.HasElevenLabsKey)
                return new JObject { ["text"] = "Der ElevenLabs-Schlüssel fehlt. Neue Texte können nicht gesprochen werden; vorbereitete Originalclips bleiben verfügbar.", ["cmd"] = "openKeys", ["button"] = "Schlüssel eintragen" };
            return null;
        }

        private void SaveSettings(JObject v, JArray topics)
        {
            var main = MainWindow.instance;
            if (main != null && main.crewChief != null && main.crewChief.running)
            {
                Notice("Crew Chief zuerst stoppen. Modelle und Berichte gelten ab dem nächsten Start.");
                return;
            }
            string fast = ((string)v["fastModel"] ?? "").Trim(), deep = ((string)v["deepModel"] ?? "").Trim();
            if (fast.Length == 0 || deep.Length == 0)
            {
                Notice("Beide Modellnamen müssen ausgefüllt sein.");
                return;
            }
            string fullName = ((string)v["driverName"] ?? "").Trim();
            string nickname = ((string)v["driverNickname"] ?? "").Trim();
            if (fullName.Length == 0 || fullName.Length > 80 || nickname.Length > 40 ||
                fullName.Any(char.IsControl) || nickname.Any(char.IsControl))
            {
                Notice("Bitte einen Fahrernamen (maximal 80 Zeichen) und optional einen Funknamen (maximal 40 Zeichen) eintragen.");
                return;
            }
            var prefs = new AiRadioPreferences();
            foreach (JObject t in topics)
            {
                string id = (string)t["id"];
                if (!AiRadioPreferences.Options.Any(o => o.Id == id)) continue;
                prefs.Set(id, (bool)t["on"] ? Int(t["seconds"], 120) : 0);
                prefs.SetTolerance(id, Int(t["minus"], 7), Int(t["plus"], 8));
            }
            var u = UserSettings.GetUserSettings();
            u.setProperty("ai_team_fast_model", fast);
            u.setProperty("ai_team_deep_model", deep);
            u.setProperty("ai_team_stt_model", ((string)v["sttModel"] ?? "").Trim());
            u.setProperty("ai_team_elevenlabs_model", ((string)v["ttsModel"] ?? "").Trim());
            u.setProperty("ai_team_reasoning_effort", ((string)v["reasoning"] ?? "none").Trim());
            u.setProperty("enable_ai_team_express", (string)v["express"] != "off");
            u.setProperty("ai_team_max_calls_per_session", Math.Max(0, Int(v["callLimit"], 300)));
            u.setProperty("ai_team_timeout_seconds", Math.Max(3, Math.Min(60, Int(v["timeout"], 12))));
            string radioLanguage = ((string)v["radioLanguage"] ?? RadioLanguage.Auto).Trim().ToLowerInvariant();
            if (radioLanguage == RadioLanguage.Auto || radioLanguage == RadioLanguage.German || radioLanguage == RadioLanguage.English || radioLanguage == RadioLanguage.Spanish)
                u.setProperty("ai_team_radio_language", radioLanguage);
            u.setProperty("ai_team_driver_name", fullName);
            u.setProperty("ai_team_driver_nickname", nickname);
            prefs.Save();
            service.ReloadSettings();
            Post(BuildInit());
            Notice("Gespeichert. Die Werte gelten ab dem nächsten Start von Crew Chief.");
        }

        private void SaveKey(string provider, string key)
        {
            key = (key ?? "").Trim();
            if (provider == "elevenlabs")
            {
                if (key.StartsWith("sk-or-")) { Notice("Das ist ein OpenRouter-Schlüssel (beginnt mit sk-or-), der gehört ins obere Feld."); return; }
                AiSecretStore.Save(key, AiSecretStore.ElevenLabsPath);
                Notice("ElevenLabs-Schlüssel gespeichert, lade die Stimmen …");
                service.PrewarmSaraPhrases();
                LoadVoices(true);
            }
            else
            {
                if (key.StartsWith("sk_") && !key.StartsWith("sk-")) { Notice("Das sieht nach einem ElevenLabs-Schlüssel aus (beginnt mit sk_), der gehört ins untere Feld."); return; }
                AiSecretStore.Save(key);
                Notice("OpenRouter-Schlüssel gespeichert, prüfe ihn …");
                Run(service.TestConnectionAsync().ContinueWith(t =>
                {
                    string result = t.Exception == null ? t.Result : t.Exception.GetBaseException().Message;
                    return result.StartsWith("OK") ? "Schlüssel funktioniert. " + result : AiTeamForm.ExplainKeyError("OpenRouter", result);
                }));
            }
            Post(BuildInit());
        }

        private void LoadVoices(bool loud)
        {
            if (service.Settings.TtsProvider == AiTtsProvider.OPENAI_COMPATIBLE)
            {
                if (!service.HasApiKey)
                {
                    if (loud) Notice("Erst den API-Schlüssel speichern.");
                    return;
                }
                if (loud) Notice("Lade die Stimmen …");
                service.ListOpenAiCompatibleVoicesAsync().ContinueWith(t =>
                {
                    if (t.Exception != null)
                    {
                        Notice(AiTeamForm.ExplainKeyError("OpenRouter", t.Exception.GetBaseException().Message));
                        return;
                    }
                    var current = new JObject();
                    foreach (string id in MemberIds) current[id] = service.Settings.VoiceFor(Member(id));
                    Post(new JObject
                    {
                        ["type"] = "voices",
                        ["list"] = new JArray(t.Result.Select(v => new JObject { ["id"] = v, ["name"] = v })),
                        ["current"] = current,
                    });
                    if (loud) Notice(t.Result.Count + " Stimmen geladen. Auswahl wird sofort gespeichert, mit „Probe“ anhören.");
                });
                return;
            }
            if (!service.HasElevenLabsKey)
            {
                if (loud) Notice("Erst den ElevenLabs-Schlüssel speichern.");
                return;
            }
            if (loud) Notice("Lade die Stimmen …");
            service.ListElevenLabsVoicesAsync().ContinueWith(t =>
            {
                if (t.Exception != null)
                {
                    Notice(AiTeamForm.ExplainKeyError("ElevenLabs", t.Exception.GetBaseException().Message));
                    return;
                }
                var current = new JObject();
                foreach (string id in MemberIds) current[id] = service.Settings.ElevenLabsVoiceFor(Member(id));
                Post(new JObject
                {
                    ["type"] = "voices",
                    ["list"] = new JArray(t.Result.Select(v => new JObject { ["id"] = v.Id, ["name"] = v.ToString() })),
                    ["current"] = current,
                });
                if (loud) Notice(t.Result.Count + " Stimmen geladen. Auswahl wird sofort gespeichert, mit „Probe“ anhören.");
            });
        }

        private void SaveVoice(TeamMember member, string voiceId)
        {
            var main = MainWindow.instance;
            if (main != null && main.crewChief != null && main.crewChief.running)
            { Notice("Crew Chief zuerst stoppen. Stimmen werden vor der nächsten Fahrt geändert."); return; }
            if (service.Settings.TtsProvider == AiTtsProvider.OPENAI_COMPATIBLE)
            {
                if (string.IsNullOrWhiteSpace(voiceId) || voiceId == service.Settings.VoiceFor(member)) return;
                SaveProperty(member == TeamMember.Mik ? "ai_team_voice_mik" : member == TeamMember.Sara ? "ai_team_voice_sara" : "ai_team_voice_ben", voiceId);
                saraPackCheckedUtc = DateTime.MinValue;
                Notice(TeamRouter.DisplayName(member) + ": Stimme gespeichert." + (member == TeamMember.Sara ? " Jetzt „Sara als Spotter erzeugen“ drücken." : ""));
                return;
            }
            if (string.IsNullOrWhiteSpace(voiceId) || voiceId == service.Settings.ElevenLabsVoiceFor(member)) return;
            SaveProperty(member == TeamMember.Mik ? "ai_team_elevenlabs_voice_mik" : member == TeamMember.Sara ? "ai_team_elevenlabs_voice_sara" : "ai_team_elevenlabs_voice_ben", voiceId);
            saraPackCheckedUtc = DateTime.MinValue;
            Notice(TeamRouter.DisplayName(member) + ": Stimme gespeichert." + (member == TeamMember.Sara ? " Jetzt „Sara als Spotter erzeugen“ drücken." : ""));
        }

        private static JObject AudioLevels()
        {
            var user = UserSettings.GetUserSettings();
            float messages = MainWindow.currentMessageVolume >= 0 ? MainWindow.currentMessageVolume : user.getFloat("messages_volume");
            return new JObject { ["messages"] = Percent(messages), ["background"] = Percent(user.getFloat("background_volume")), ["ben"] = Percent(CrewVoiceLevels.Get("ben")), ["mik"] = Percent(CrewVoiceLevels.Get("mik")), ["sara"] = Percent(CrewVoiceLevels.Get("sara")) };
        }

        private static int Percent(float value)
        { return float.IsNaN(value) || float.IsInfinity(value) ? 0 : (int)Math.Round(Math.Max(0, Math.Min(1, value)) * 100); }

        private void SetAudioLevel(string channel, JToken value, bool persist)
        {
            int percent;
            if ((channel != "messages" && channel != "background" && channel != "ben" && channel != "mik" && channel != "sara") || value == null ||
                value.Type != JTokenType.Integer || !int.TryParse(value.ToString(), out percent) || percent < 0 || percent > 100)
            { Notice("Lautstärke muss zwischen 0 und 100 Prozent liegen."); return; }
            float volume = percent / 100f;
            var main = MainWindow.instance;
            var user = UserSettings.GetUserSettings();
            if (channel == "ben" || channel == "mik" || channel == "sara")
            {
                CrewVoiceLevels.Set(channel, volume);
                user.setProperty("ai_team_volume_" + channel, volume);
                if (persist) user.saveUserSettings();
            }
            else if (channel == "messages")
            {
                if (main != null) main.updateMessagesVolume(volume, persist, true);
                else { MainWindow.currentMessageVolume = volume; user.setProperty("messages_volume", volume); if (persist) user.saveUserSettings(); }
            }
            else if (main != null) main.updateBackgroundVolume(volume, persist, true);
            else { user.setProperty("background_volume", volume); if (persist) user.saveUserSettings(); }
            Post(new JObject { ["type"] = "audioLevels", ["audioLevels"] = AudioLevels() });
        }

        private void TestMikNumbers(bool spelled)
        {
            if (MainWindow.instance != null && MainWindow.instance.IsAppRunning)
            { Notice("Für die Zahlenprobe Crew Chief zuerst stoppen."); return; }
            string text = spelled
                ? "Zahlenprobe. Rundenzeit: eine Minute zweiundfünfzig Komma drei zwei acht. Abstand: null Komma sieben Sekunden. Reifendruck: sechsundzwanzig Komma fünf PSI. Öltemperatur: einhundertzwei Grad."
                : "Zahlenprobe. Rundenzeit: 1:52,328. Abstand: 0,7 Sekunden. Reifendruck: 26,5 PSI. Öltemperatur: 102 Grad.";
            Run(service.SpeakAsync(TeamMember.Mik, text, true, CancellationToken.None).ContinueWith(t => t.Exception == null ? null : t.Exception.GetBaseException().Message));
        }

        private void TestRacePhrase(string situation, string speaker, int variant)
        {
            if (MainWindow.instance != null && MainWindow.instance.IsAppRunning)
            { Notice("Für die Rennfunkprobe Crew Chief zuerst stoppen."); return; }
            if ((speaker != "ben" && speaker != "mik") || variant < 0 || variant > 15) return;
            var member = Member(speaker);
            if (!service.Settings.IsMemberEnabled(member))
            { Notice("Aktiviere zuerst die gewählte Stimme in Team & Audio."); return; }
            string sample = RadioPhraseCatalog.Current.Preview(situation, variant, service.Settings.RadioName);
            if (string.IsNullOrEmpty(sample)) return;
            string fileStatus = RadioPhraseCatalog.CustomFileInvalid ? " Die Vorlagendatei ist ungültig, es gelten die Standards." : "";
            Run(service.SpeakAsync(member, sample, true, CancellationToken.None).ContinueWith(t =>
                t.Exception == null ? "Rennfunkprobe: " + sample + fileStatus : "Sprachprobe fehlgeschlagen."));
        }

        private void TestVoice(TeamMember member)
        {
            string text = member == TeamMember.Ben ? "Ben hier. Ich hab die Strategie im Blick und melde mich, wenn sich was ergibt."
                : member == TeamMember.Sara ? "Sara hier. Ich hab die Seiten im Blick."
                : "Mik hier. Funk steht, ich hab das Auto im Blick.";
            Run(service.SpeakAsync(member, text, true, CancellationToken.None).ContinueWith(t => t.Exception == null ? null : t.Exception.GetBaseException().Message));
        }

        private static JArray RecordSims() =>
            new JArray(PersonalBestStore.OverviewCached().Select(p => new JObject { ["game"] = p.Key, ["count"] = p.Value }));

        private static JObject RecordsState(JObject o)
        {
            o["records"] = PersonalBestStore.Enabled;
            o["recordSims"] = RecordSims();
            return o;
        }

        private void SaveProperty(string name, object value)
        {
            var main = MainWindow.instance;
            if (main != null && main.crewChief != null && main.crewChief.running)
            {
                Notice("Crew Chief zuerst stoppen. Audio- und Mikrofoneinstellungen gelten ab der nächsten Fahrt.");
                // Die Auswahl im Cockpit darf nicht etwas anzeigen, das nicht gespeichert wurde.
                Post(BuildInit());
                return;
            }
            UserSettings.GetUserSettings().setProperty(name, value);
            UserSettings.GetUserSettings().saveUserSettings();
            service.ReloadSettings();
            saraPackCheckedUtc = DateTime.MinValue;
        }

        private void OnStatus(string text)
        {
            Notice(text);
        }

        private void Run(Task<string> task)
        {
            task.ContinueWith(t => Notice(t.Exception == null ? t.Result : "Fehler: " + t.Exception.GetBaseException().Message));
        }

        private RrcaUpdater.Release pendingUpdate;
        // Beim Programmstart einmal nachfragen, danach bleibt nur der Knopf
        private static bool updateAsked;

        private async void CheckForUpdate()
        {
            var release = await RrcaUpdater.CheckAsync();
            if (release == null || IsDisposed) return;
            pendingUpdate = release;
            bool ask = !updateAsked && !(MainWindow.instance?.crewChief?.running ?? false);
            updateAsked = true;
            Post(new JObject { ["type"] = "update", ["version"] = release.Tag, ["ask"] = ask });
        }

        private async void InstallUpdate(string uiLanguage)
        {
            var release = pendingUpdate;
            if (release == null) return;
            string L(string de, string en, string es) => uiLanguage == "en" ? en : uiLanguage == "es" ? es : de;
            if (!RrcaUpdater.CanWriteProgramFolder())
            {
                // Programmordner ohne Schreibrecht (z. B. unter Programme): dann nur die Download-Seite öffnen
                if (MessageBox.Show(this, L("RRCA " + release.Tag + " ist verfügbar. Download-Seite öffnen?",
                        "RRCA " + release.Tag + " is available. Open the download page?",
                        "RRCA " + release.Tag + " está disponible. ¿Abrir la página de descarga?"),
                        "RRCA", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                    System.Diagnostics.Process.Start(RrcaUpdater.ReleasesPage);
                return;
            }
            if (MessageBox.Show(this, L("RRCA " + release.Tag + " jetzt installieren? RRCA wird dafür beendet und startet danach neu. Schlüssel, Profile und Gedächtnis bleiben erhalten.",
                    "Install RRCA " + release.Tag + " now? RRCA will close and restart afterwards. Your keys, profiles and memory are kept.",
                    "¿Instalar RRCA " + release.Tag + " ahora? RRCA se cerrará y volverá a abrirse. Tus claves, perfiles y memoria se conservan."),
                    "RRCA", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Notice(L("Update wird heruntergeladen …", "Downloading update …", "Descargando actualización …"));
            string error = await RrcaUpdater.PrepareAsync(release, null);
            if (error != null)
            {
                Notice(L("Update fehlgeschlagen (" + error + "). Die Download-Seite öffnet sich.", "Update failed (" + error + "). Opening the download page.", "La actualización falló (" + error + "). Se abre la página de descarga."));
                System.Diagnostics.Process.Start(RrcaUpdater.ReleasesPage);
                return;
            }
            // Austausch läuft im Hintergrund, sobald dieser Prozess beendet ist
            try { MainWindow.instance?.Close(); } catch (Exception) { }
            Application.Exit();
        }

        private void Notice(string text)
        {
            if (!string.IsNullOrEmpty(text)) Post(new JObject { ["type"] = "notice", ["text"] = text });
        }

        private void Post(JObject message)
        {
            int generation = Volatile.Read(ref pageGeneration);
            PostToUi(() =>
            {
                if (!navigationSucceeded || generation != pageGeneration ||
                    !bridgeReady && (string)message["type"] != "handshake") return;
                try { web.CoreWebView2?.PostWebMessageAsJson(message.ToString(Formatting.None)); }
                catch (InvalidOperationException e) { Log.Warning("RRCA WebView2 send: " + e.Message); }
                catch (System.Runtime.InteropServices.COMException e) { Log.Warning("RRCA WebView2 send: " + e.Message); }
            });
        }

        private void PostToUi(Action action)
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try { BeginInvoke(new Action(() => { if (!IsDisposed && !Disposing) action(); })); }
            catch (InvalidOperationException) { /* The window handle was destroyed during shutdown. */ }
        }

        private static TeamMember Member(string id)
        {
            return id == "mik" ? TeamMember.Mik : id == "sara" ? TeamMember.Sara : TeamMember.Ben;
        }

        private static int Int(JToken token, int fallback)
        {
            int n;
            return token != null && int.TryParse(token.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : fallback;
        }

        private static string Name(OpponentData op)
        {
            return op == null || string.IsNullOrEmpty(op.DriverRawName) ? "?" : op.DriverRawName;
        }

        private static string LapTime(float seconds)
        {
            var t = TimeSpan.FromSeconds(seconds);
            return (int)t.TotalMinutes + ":" + t.Seconds.ToString("00") + "," + t.Milliseconds.ToString("000");
        }

        private static string SessionName(SessionType type)
        {
            switch (type)
            {
                case SessionType.Race: return "Rennen";
                case SessionType.Qualify: return "Qualifying";
                case SessionType.Practice: return "Training";
                case SessionType.HotLap: return "Hotlap";
                default: return "";
            }
        }

        internal static string Version()
        {
            try
            {
                string file = Path.Combine(Application.StartupPath, "VERSION.txt");
                var lines = File.Exists(file) ? File.ReadAllLines(file) : new string[0];
                var commit = lines.FirstOrDefault(l => l.StartsWith("Commit:"));
                var version = lines.FirstOrDefault(l => l.StartsWith("Version:"));
                string label = version == null ? "Vorschau" : version.Substring(8).Trim();
                if (commit != null) return label + " · " + commit.Substring(7).Trim().Substring(0, 7);
                if (version != null) return label;
            }
            catch (Exception) { }
            return "Vorschau";
        }
    }
}
