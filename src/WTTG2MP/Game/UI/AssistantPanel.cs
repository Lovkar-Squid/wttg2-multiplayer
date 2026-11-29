using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WTTG2MP.Core.Assistant;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using WTTG2MP.Game.Assistant;
using WTTG2MP.Game.UI.Kit;

namespace WTTG2MP.Game.UI
{
    /// <summary>
    /// The in-game Assistant ("Assistant.exe", F6 by default; 0.14.0): a window in the console's style that fills itself from the
    /// game. Tabs: <b>Keys</b> (the keys the hacker was shown, with number and hash, a copy button, the key sites visited),
    /// <b>Sites</b> (the timed deep-web sites open now and their hours, the console's list; then the sites he opened, marked KEY where the key cue lit up for him), <b>Wifi</b> (the network, the
    /// police trace and the networks he cracked) and <b>Notes</b> (a free text kept per run in a file of our own). The footer
    /// button opens the fan web tool it was inspired by (what F6 did before). Works in single player and as host; a guest in a
    /// mirror of the host's world has no PC of its own, so it gets the notes and the link only. While it is open in a game world
    /// the player's controls are locked and the cursor is free, as with the cheat window.
    /// </summary>
    internal sealed class AssistantPanel
    {
        const float WinW = 640f;
        public const int Tabs = 7;
        public const int TabKeys = 0, TabSites = 1, TabWifi = 2, TabTenants = 3, TabThreats = 4, TabLucas = 5, TabNotes = 6;

        sealed class KeyRow
        {
            public RectTransform Rt;
            public UBadge Badge;
            public Text Hash;
        }

        sealed class SiteRow
        {
            public RectTransform Rt;
            public UBadge Badge;
            public Text Title, Address;
        }

        sealed class TimedRow
        {
            public RectTransform Rt;
            public UBadge State;
            public Text Title, When;
        }

        readonly MpConfig cfg;
        readonly AssistantData data;
        readonly NoteBook notes;
        readonly List<KeyRow> keyRows = new List<KeyRow>();
        readonly List<SiteRow> siteRows = new List<SiteRow>();
        readonly List<TimedRow> timedRows = new List<TimedRow>();
        readonly RectTransform[] pages = new RectTransform[Tabs];

        RectTransform layer;
        UWindow win;
        UTabBar tabs;
        float pageW, pageH;
        bool open;
        bool wasLive;
        int lastThreat = -1;
        float nextRefresh;
        string notesRun = "";
        bool settingNotes;
        float copiedAt = -100f;

        // keys page
        Text keyLine, keyEmpty, copiedText;
        UButton copyButton;
        // sites page
        Text siteSummary, siteHint, siteMore, timedInfo, timedNone;
        RectTransform siteContent, ScrollHost;
        // wifi page
        Text netLine, traceHead, traceDetail;
        Image traceBar;
        AssistantList wifiList;
        UButton wifiFilter;
        bool wifiOnlyVisible;
        float wifiAt = -100f;
        int wifiErrors, threatErrors;
        // tenants page
        InputField tenantSearch;
        Text tenantSummary;
        AssistantList tenantList;
        string tenantQuery;
        int tenantCount = -1;
        // threats page
        AssistantList threatList;
        // Lucas trainer page
        LucasTrainer trainer;
        readonly TrainerAudio trainerAudio = new TrainerAudio();
        Text trainerNote, trainerFeedback, trainerScore;
        UButton trainerPlay, trainerAgain, trainerYes, trainerNo, trainerReal, trainerReset;
        // notes page
        InputField notesField;
        Text notesStatus;
        // every page
        Text unavailable;
        UButton webButton;

        public AssistantPanel(MpConfig cfg, AssistantData data, string notesFolder)
        {
            this.cfg = cfg;
            this.data = data;
            notes = new NoteBook(notesFolder);
        }

        public bool Open { get { return open; } }
        public int Tab { get { return tabs != null ? tabs.Selected : 0; } }
        public NoteBook Notes { get { return notes; } }
        public RectTransform Layer { get { return layer; } }

        /// <summary>The last text the copy button put on the clipboard (smoke).</summary>
        public string LastCopied { get; private set; }

        public int KeyRowsShown { get { return CountActive(keyRows, r => r.Rt); } }
        public int SiteRowsShown { get { return CountActive(siteRows, r => r.Rt); } }
        public int SiteRowsMarked { get { return CountMarked(); } }
        /// <summary>The timed sites block at the top of the Sites tab (smoke).</summary>
        public int TimedRowsShown { get { return CountActive(timedRows, r => r.Rt); } }
        public string TimedRowText(int i) { return i < timedRows.Count && timedRows[i].Rt.gameObject.activeSelf ? timedRows[i].State.Rt.GetComponentInChildren<Text>().text + " " + timedRows[i].Title.text + " | " + timedRows[i].When.text : null; }
        public string KeyRowText(int i) { return i < keyRows.Count && keyRows[i].Rt.gameObject.activeSelf ? keyRows[i].Badge.Rt.GetComponentInChildren<Text>().text + " " + keyRows[i].Hash.text : null; }
        public string SiteRowText(int i) { return i < siteRows.Count && siteRows[i].Rt.gameObject.activeSelf ? siteRows[i].Title.text + " | " + siteRows[i].Address.text : null; }
        public string TraceText { get { return traceHead != null ? traceHead.text : null; } }
        public string UnavailableText { get { return unavailable != null && unavailable.gameObject.activeSelf ? unavailable.text : null; } }
        public int CrackedRowsShown { get { return wifiList != null ? wifiList.Count(LineKind.Cracked) : 0; } }
        public string CrackedRowText(int i) { return wifiList != null ? wifiList.Nth(LineKind.Cracked, i) : null; }
        /// <summary>The wifi page's text lines (smoke).</summary>
        public AssistantList WifiList { get { return wifiList; } }
        public UButton WifiFilterButton { get { return wifiFilter; } }
        public AssistantList TenantList { get { return tenantList; } }
        public InputField TenantSearch { get { return tenantSearch; } }
        public AssistantList ThreatList { get { return threatList; } }
        public LucasTrainer Trainer { get { return trainer; } }
        public TrainerAudio TrainerSound { get { return trainerAudio; } }
        public UButton TrainerPlayButton { get { return trainerPlay; } }
        public UButton TrainerYesButton { get { return trainerYes; } }
        public UButton TrainerNoButton { get { return trainerNo; } }
        public string TrainerFeedbackText { get { return trainerFeedback != null ? trainerFeedback.text : null; } }
        public string TrainerScoreText { get { return trainerScore != null ? trainerScore.text : null; } }

        static int CountActive<T>(List<T> rows, System.Func<T, Component> rt)
        {
            int n = 0;
            foreach (T r in rows) if (rt(r).gameObject.activeSelf) n++;
            return n;
        }

        int CountMarked()
        {
            int n = 0;
            foreach (SiteRow r in siteRows) if (r.Rt.gameObject.activeSelf && r.Badge.Rt.gameObject.activeSelf) n++;
            return n;
        }

        /// <summary>The window's buttons (smoke: a click through the mod UI).</summary>
        public UButton WebButton { get { return webButton; } }
        public UButton CopyButton { get { return copyButton; } }

        public void Toggle(bool on) { open = on; }

        public void SelectTab(int i)
        {
            if (win == null) Build();
            tabs.Select(i, true);
        }

        /// <summary>Every frame: the key, the lock, the notes file.</summary>
        public void Update(bool guestMirror)
        {
            bool live = GameBridge.Phase == GamePhase.Live;
            if (Input.GetKeyDown(cfg.AssistantKey.Value) || Plugin.SmokeAssistantKey)
            {
                Plugin.SmokeAssistantKey = false;
                open = !open;
            }
            // The window closes when a world starts or ends: its lock (given back when the last mod window closes) must not
            // outlive the world it was taken in.
            if (live != wasLive)
            {
                if (open) MpLog.Info("assistant window closed: the world " + (live ? "started" : "ended"));
                open = false;
                wasLive = live;
            }
            // A threat, its end or a hack may take the player's controls and camera: close on every change, as the cheat window does.
            int threat = live ? ThreatState() : -1;
            if (open && threat != lastThreat && lastThreat >= 0 && threat >= 0)
            {
                open = false;
                MpLog.Info("assistant window closed: the threat state changed");
            }
            lastThreat = threat;
            bool engaged = Plugin.Instance.OperatorGuest.Engaged; // the console already has a free cursor
            GameLock.Hold(this, open && live && !engaged);
            UpdateNotesRun(guestMirror);
            notes.Tick(Time.realtimeSinceStartup);
            if (!open) notes.Flush();
        }

        /// <summary>The enemy mutex and the hack as one number (-1 when it cannot be read).</summary>
        static int ThreatState()
        {
            try
            {
                return (int)EnemyManager.State * 2 + (StateManager.BeingHacked ? 1 : 0);
            }
            catch (System.Exception)
            {
                return -1;
            }
        }

        /// <summary>The notes belong to the run: the world's keys tell it (a guest in a mirror: the host's name).</summary>
        void UpdateNotesRun(bool guestMirror)
        {
            string run = "";
            if (data.Live) run = data.RunId;
            else if (guestMirror && GameBridge.Phase == GamePhase.Live) run = "guest-" + (string.IsNullOrEmpty(Plugin.Instance.Session.PeerName) ? "host" : Plugin.Instance.Session.PeerName);
            if (run == notesRun) return;
            notesRun = run;
            notes.Open(run);
            if (notesField != null) SetNotesText(notes.Text);
            if (notes.LastError != null) MpLog.Warn("assistant: " + notes.LastError);
        }

        void SetNotesText(string s)
        {
            settingNotes = true;
            try { notesField.text = s; }
            finally { settingNotes = false; }
        }

        public void Flush() { notes.Flush(); }

        public void Tick()
        {
            if (!open)
            {
                trainerAudio.Stop();
                if (layer != null && layer.gameObject.activeSelf) layer.gameObject.SetActive(false);
                return;
            }
            if (win == null) Build();
            if (!layer.gameObject.activeSelf)
            {
                layer.gameObject.SetActive(true);
                nextRefresh = 0f;
            }
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.1f;
            win.SetTitle("Assistant.exe  ·  [" + cfg.AssistantKey.Value + "]");
            Refresh();
        }

        // ---------------------------------------------------------------- build

        void Build()
        {
            UiRoot root = UiRoot.Get();
            layer = root.Layer("Assistant", 31);
            float h = Mathf.Min(700f, root.Height - 40f);
            win = new UWindow(layer, "Assistant.exe", UiIcon.Key, 16f, 16f, WinW, h, () => open = false);
            float bodyW = WinW - 24f, bodyH = h - UWindow.TitleHeight - 18f;
            tabs = new UTabBar(win.Body, new[] { "Keys", "Sites", "Wifi", "Tenants", "Threats", "Lucas", "Notes" },
                null, i => nextRefresh = 0f, 0f, 0f, bodyW, 28f);
            pageW = bodyW;
            pageH = bodyH - 34f - 66f;
            for (int i = 0; i < Tabs; i++) pages[i] = Ui.Place(Ui.Rect(win.Body, "Page" + i), 0f, 34f, pageW, pageH);

            BuildKeys(pages[TabKeys]);
            BuildSites(pages[TabSites]);
            BuildWifi(pages[TabWifi]);
            BuildTenants(pages[TabTenants]);
            threatList = new AssistantList(pages[TabThreats], "ThreatList");
            threatList.Place(0f, 0f, pageW, pageH);
            BuildLucas(pages[TabLucas]);
            BuildNotes(pages[TabNotes]);

            unavailable = Ui.Text(win.Body, "Unavailable", "", 14, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft);
            Ui.Place(unavailable.rectTransform, 4f, 42f, pageW - 8f, 120f);

            float fy = bodyH - 62f;
            Image line = Ui.Image(win.Body, "FooterLine", UiTheme.White, UiTheme.C(Palette.Edge, 0.25f));
            Ui.Place(line.rectTransform, 0f, fy, bodyW, 1f);
            webButton = Ui.Button(win.Body, "Open the web Assistant", cfg.OpenAssistant, UiIcon.Globe).At(0f, fy + 8f, bodyW, 28f);
            webButton.Tip("Opens the fan tool WTTG2 Assistant in your web browser: " + Core.Ui.AssistantLink.Resolve(cfg.AssistantUrl.Value));
            Text credit = Ui.Text(win.Body, "Credit", "Inspired by the fan tool WTTG2 Assistant by FierceThundr. This panel fills itself from the game.", 12,
                UiTheme.C(Palette.TextFaint), TextAnchor.UpperLeft);
            Ui.Place(credit.rectTransform, 2f, fy + 40f, bodyW - 4f, 18f);
            Ui.SetFit(credit, credit.text, bodyW - 4f);
            tabs.Select(0, false);
        }

        void BuildKeys(RectTransform page)
        {
            keyLine = Ui.Text(page, "KeyLine", "", 14, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft);
            Ui.Place(keyLine.rectTransform, 2f, 2f, pageW - 4f, 22f);
            copyButton = Ui.Button(page, "Copy the keys", CopyKeys, UiIcon.Link).At(0f, 30f, 170f, 26f);
            copyButton.Tip("Copies the keys you have found, one \"number - hash\" line each, to the clipboard.");
            copiedText = Ui.Text(page, "Copied", "copied", 13, UiTheme.C(Palette.Ok), TextAnchor.MiddleLeft);
            Ui.Place(copiedText.rectTransform, 180f, 30f, 200f, 26f);
            keyEmpty = Ui.Text(page, "KeyEmpty", "No key shown to you yet. A key lands here as soon as the game shows it: on a page, or as a Key file on your desktop.",
                13, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft);
            Ui.Place(keyEmpty.rectTransform, 2f, 66f, pageW - 4f, 60f);
            for (int i = 0; i < PcState.TotalKeys; i++)
            {
                var r = new KeyRow { Rt = Ui.Rect(page, "Key" + i) };
                Ui.Place(r.Rt, 0f, 64f + i * 34f, pageW, 30f);
                Image bg = Ui.Image(r.Rt, "Bg", UiTheme.Panel(5), UiTheme.C(Palette.GlassLight));
                Ui.Fill(bg.rectTransform);
                r.Badge = new UBadge(r.Rt, "KEY", Palette.Accent, 6f, 6f, 54f, 18f, 12);
                r.Hash = Ui.Text(r.Rt, "Hash", "", 15, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Mono);
                r.Hash.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.Hash.rectTransform, 70f, 0f, pageW - 76f, 30f);
                keyRows.Add(r);
            }
        }

        void BuildSites(RectTransform page)
        {
            Text head = Ui.Header(page, "Timed sites", 0f, 0f, pageW, UiIcon.Clock);
            UTip.On(head.gameObject, "These deep-web sites only answer during part of every in-game hour (a quarter or a half of it, bounds included); outside it the game shows 'not found'. "
                + "Times are the game clock, the time left in brackets is real time. It says nothing about which sites hold keys.");
            timedInfo = Ui.Text(page, "TimedInfo", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Mono);
            timedInfo.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(timedInfo.rectTransform, 2f, 22f, pageW - 4f, 16f);
            timedNone = Ui.Text(page, "TimedNone", "none known yet", 12, UiTheme.C(Palette.TextFaint), TextAnchor.MiddleLeft, FontRole.Mono);
            Ui.Place(timedNone.rectTransform, 2f, 40f, pageW - 4f, 16f);
            float rw = pageW - 8f;
            for (int i = 0; i < TimedSites.MaxRows; i++)
            {
                var r = new TimedRow { Rt = Ui.Rect(page, "Timed" + i) };
                Image back = Ui.Image(r.Rt, "Back", UiTheme.Panel(3), UiTheme.C(Palette.GlassLight, 0.35f), true);
                Ui.Fill(back.rectTransform);
                r.State = new UBadge(r.Rt, "OPEN", Palette.Ok, 4f, 2.5f, 40f, 15f);
                r.Title = Ui.Text(r.Rt, "Title", "", 13, UiTheme.C(Palette.Text));
                r.Title.horizontalOverflow = HorizontalWrapMode.Overflow;
                r.When = Ui.Text(r.Rt, "When", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleRight, FontRole.Mono);
                r.When.horizontalOverflow = HorizontalWrapMode.Overflow;
                Ui.Place(r.When.rectTransform, rw - 230f, 0f, 226f, 20f);
                timedRows.Add(r);
            }
            siteSummary = Ui.Text(page, "Summary", "", 14, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft);
            Ui.Place(siteSummary.rectTransform, 2f, 2f, pageW - 4f, 22f);
            siteHint = Ui.Text(page, "Hint", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft);
            ScrollRect sr;
            siteContent = Ui.Scroll(page, "Sites", out sr);
            siteMore = Ui.Text(siteContent, "More", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft);
            ScrollHost = (RectTransform)sr.transform;
        }

        void BuildWifi(RectTransform page)
        {
            Ui.Header(page, "Network", 0f, 0f, pageW, UiIcon.Wifi);
            netLine = Ui.Text(page, "Net", "", 15, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft);
            Ui.Place(netLine.rectTransform, 2f, 26f, pageW - 4f, 22f);
            Ui.Header(page, "Police trace", 0f, 58f, pageW, UiIcon.Warning);
            traceHead = Ui.Text(page, "Trace", "", 30, UiTheme.C(Palette.Ok), TextAnchor.MiddleLeft, FontRole.Mono);
            traceHead.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(traceHead.rectTransform, 2f, 84f, pageW - 4f, 40f);
            traceDetail = Ui.Text(page, "TraceDetail", "", 13, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft);
            Ui.Place(traceDetail.rectTransform, 2f, 128f, pageW - 4f, 36f);
            traceBar = Ui.Image(page, "TraceBar", UiTheme.White, UiTheme.C(Palette.Ok));
            Ui.Place(traceBar.rectTransform, 2f, 168f, 0f, 6f);
            wifiFilter = Ui.Button(page, "Showing all networks", () =>
            {
                wifiOnlyVisible = !wifiOnlyVisible;
                wifiAt = -100f;
                nextRefresh = 0f;
            }, UiIcon.Wifi).At(0f, 182f, 260f, 26f);
            wifiFilter.Tip("Switches the list between every network the game has and only the ones that reach your dongle right now.");
            wifiList = new AssistantList(page, "WifiList");
            wifiList.Place(0f, 214f, pageW, pageH - 214f);
        }

        void BuildTenants(RectTransform page)
        {
            tenantSearch = Ui.Input(page, "TenantSearch", "", 60, false, "Search: a name, a unit, an age, a word of the notes, or \"doll\" for the doll maker's targets");
            Ui.Place((RectTransform)tenantSearch.transform, 0f, 0f, pageW, 28f);
            tenantSummary = Ui.Text(page, "TenantSummary", "", 13, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft);
            Ui.Place(tenantSummary.rectTransform, 2f, 32f, pageW - 4f, 20f);
            tenantList = new AssistantList(page, "TenantList");
            tenantList.Place(0f, 56f, pageW, pageH - 56f);
        }

        void BuildLucas(RectTransform page)
        {
            Ui.Header(page, "Lucas trainer", 0f, 0f, pageW, UiIcon.Knock);
            Text intro = Ui.Text(page, "TrainerIntro", "When your front door is locked, Lucas picks the lock and the game plays a door knob rattle. Learn to tell it from the other door noises: "
                + "press Play, listen, then say whether that was the lock pick. These are the game's own sounds.", 13, UiTheme.C(Palette.TextDim), TextAnchor.UpperLeft);
            Ui.Place(intro.rectTransform, 2f, 28f, pageW - 4f, 54f);
            trainerNote = Ui.Text(page, "TrainerNote", "", 13, UiTheme.C(Palette.Warn), TextAnchor.UpperLeft);
            Ui.Place(trainerNote.rectTransform, 2f, 350f, pageW - 4f, 40f);
            trainerPlay = Ui.Button(page, "Play a sound", PlayNextSound, UiIcon.Sensor).At(0f, 92f, 210f, 34f);
            trainerPlay.Tip("Plays one sound of the game: the lock pick or a similar one.");
            trainerAgain = Ui.Button(page, "Hear it again", () =>
            {
                if (trainer != null && !string.IsNullOrEmpty(trainer.Current)) trainerAudio.Play(trainer.Current);
            }, null).At(220f, 92f, 160f, 34f);
            trainerYes = Ui.Button(page, "That was the lock pick", () => AnswerSound(true), UiIcon.Check).At(0f, 138f, 290f, 36f);
            trainerNo = Ui.Button(page, "Not the lock pick", () => AnswerSound(false), UiIcon.Close).At(300f, 138f, 290f, 36f);
            trainerFeedback = Ui.Text(page, "TrainerFeedback", "", 15, UiTheme.C(Palette.Ok), TextAnchor.UpperLeft);
            trainerFeedback.fontStyle = FontStyle.Bold;
            Ui.Place(trainerFeedback.rectTransform, 2f, 186f, pageW - 4f, 44f);
            trainerScore = Ui.Text(page, "TrainerScore", "", 14, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft, FontRole.Mono);
            trainerScore.horizontalOverflow = HorizontalWrapMode.Overflow;
            Ui.Place(trainerScore.rectTransform, 2f, 234f, pageW - 4f, 24f);
            trainerReal = Ui.Button(page, "Hear the real lock pick", () => trainerAudio.Play(LucasTrainer.LockPickId), UiIcon.Lock).At(0f, 270f, 250f, 30f);
            trainerReal.Tip("Plays the lock pick sound so you know what to listen for.");
            trainerReset = Ui.Button(page, "Reset the score", () => { if (trainer != null) trainer.Reset(); trainerAudio.Stop(); }, null).At(260f, 270f, 170f, 30f);
            Text credit = Ui.Text(page, "TrainerCredit", "Only the game's own sounds, played from your installed game while it runs. Nothing is saved or shipped.", 12,
                UiTheme.C(Palette.TextFaint), TextAnchor.UpperLeft);
            Ui.Place(credit.rectTransform, 2f, 312f, pageW - 4f, 34f);
        }

        void PlayNextSound()
        {
            if (trainer == null || !trainer.Ready) return;
            string id = trainer.NextRound();
            if (id != null && !trainerAudio.Play(id)) MpLog.Warn("assistant: the game has no clip for " + id);
        }

        void AnswerSound(bool saidLockPick)
        {
            if (trainer == null) return;
            trainer.Answer(saidLockPick);
        }

        void RefreshLucas()
        {
            // The sound table exists once a world is staged; build the quiz as soon as it is there (again if it had no lock pick before).
            if (trainer == null || !trainer.Ready)
            {
                List<string> have = TrainerAudio.Available();
                if (have.Count > 0 && (trainer == null || have.Count != trainer.DecoyCount + (trainer.LockPickAvailable ? 1 : 0)))
                    trainer = new LucasTrainer(have, System.Environment.TickCount);
            }
            bool ready = trainer != null && trainer.Ready;
            Ui.Set(trainerNote, ready ? "" : "The game's sounds are not loaded yet, or this game does not have the lock pick sound.");
            Ui.SetActive(trainerNote, !ready);
            trainerPlay.Interactable = ready;
            trainerPlay.SetText(ready && trainer.Rounds + (trainer.RoundOpen ? 1 : 0) > 0 ? "Next sound" : "Play a sound");
            trainerAgain.Interactable = ready && !string.IsNullOrEmpty(trainer.Current);
            trainerYes.Interactable = ready && trainer.RoundOpen;
            trainerNo.Interactable = ready && trainer.RoundOpen;
            trainerReal.Interactable = ready;
            trainerReset.Interactable = ready && (trainer.Rounds > 0 || trainer.RoundOpen);
            string fb = ready ? (trainer.RoundOpen ? "Listening: was that the lock pick?" : trainer.Feedback()) : "";
            Ui.Set(trainerFeedback, fb);
            Ui.Tint(trainerFeedback, UiTheme.C(trainer != null && !trainer.RoundOpen && trainer.LastCorrect == false ? Palette.Warn : Palette.Ok));
            Ui.Set(trainerScore, ready ? trainer.ScoreLine() : "");
        }

        void BuildNotes(RectTransform page)
        {
            notesField = Ui.Input(page, "Notes", "", NoteBook.MaxChars, false, "Your notes for this run: sites, passwords, anything. Saved in a file of our own, never in the game's save.");
            Ui.Place((RectTransform)notesField.transform, 0f, 0f, pageW, pageH - 26f);
            notesField.lineType = InputField.LineType.MultiLineNewline;
            Text t = notesField.textComponent;
            t.alignment = TextAnchor.UpperLeft;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            Text ph = (Text)notesField.placeholder;
            ph.alignment = TextAnchor.UpperLeft;
            ph.horizontalOverflow = HorizontalWrapMode.Wrap;
            ph.verticalOverflow = VerticalWrapMode.Truncate;
            Ui.Fill(t.rectTransform, 8f, 6f, 8f, 6f);
            Ui.Fill(ph.rectTransform, 8f, 6f, 8f, 6f);
            notesField.text = notes.Text;
            notesField.onValueChanged.AddListener(s =>
            {
                if (!settingNotes) notes.Set(s, Time.realtimeSinceStartup);
            });
            notesStatus = Ui.Text(page, "NotesStatus", "", 12, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft);
            Ui.Place(notesStatus.rectTransform, 2f, pageH - 22f, pageW - 4f, 20f);
        }

        // ---------------------------------------------------------------- refresh

        void Refresh()
        {
            int tab = tabs.Selected;
            bool live = data.Live;
            // the notes work everywhere, the threat guide anywhere a game world runs (it only reads the difficulty in an own world)
            bool inWorld = GameBridge.Phase == GamePhase.Live;
            bool worldTab = tab == TabThreats || tab == TabLucas;
            for (int i = 0; i < Tabs; i++) Ui.SetActive(pages[i], i == tab && (i == TabNotes || ((i == TabThreats || i == TabLucas) ? inWorld : live)));
            bool gone = tab != TabNotes && (worldTab ? !inWorld : !live);
            if (tab != TabLucas) trainerAudio.Stop();
            Ui.SetActive(unavailable, gone);
            if (gone)
            {
                Ui.Set(unavailable, GameBridge.Phase == GamePhase.Live
                    ? "The hacker's keys, sites, wifi and tenants are on the host's PC: look at the console or the hacker feed. The notes and the web link work here."
                    : "Keys, sites, wifi, tenants and the threat guide fill in while a game is running. Start or continue a game, then press " + cfg.AssistantKey.Value + ".");
            }
            if (live)
            {
                if (tab == TabKeys) RefreshKeys();
                else if (tab == TabSites) RefreshSites();
                else if (tab == TabWifi) RefreshWifi();
                else if (tab == TabTenants) RefreshTenants();
            }
            if (tab == TabThreats && inWorld) RefreshThreats();
            if (tab == TabLucas && inWorld) RefreshLucas();
            if (tab == TabNotes) RefreshNotes();
        }

        void RefreshKeys()
        {
            IList<KeyEntry> found = data.KeysFound;
            Ui.Set(keyLine, KeyTally.Line(found.Count, data.KeySitesVisited));
            copyButton.Interactable = found.Count > 0;
            Ui.SetActive(copiedText, Time.unscaledTime - copiedAt < 3f);
            Ui.SetActive(keyEmpty, found.Count == 0);
            for (int i = 0; i < keyRows.Count; i++)
            {
                bool on = i < found.Count;
                Ui.SetActive(keyRows[i].Rt, on);
                if (!on) continue;
                keyRows[i].Badge.Set("KEY " + found[i].Number, Palette.Accent);
                Ui.Set(keyRows[i].Hash, found[i].Hash);
            }
        }

        void CopyKeys()
        {
            string text = KeyBook.CopyText(new List<KeyEntry>(data.KeysFound));
            if (text.Length == 0) return;
            GUIUtility.systemCopyBuffer = text;
            LastCopied = text;
            copiedAt = Time.unscaledTime;
            MpLog.Info("assistant: copied " + data.KeysFound.Count + " key(s) to the clipboard");
        }

        /// <summary>The timed sites (the console's reader and formatting, read live every refresh); returns the y below the block.</summary>
        float RefreshTimed()
        {
            PcState pc = data.Pc;
            List<TimedSiteRow> rows = TimedSites.Build(pc, 0);
            Ui.SetActive(timedInfo, rows.Count > 0);
            Ui.SetActive(timedNone, rows.Count == 0);
            if (rows.Count == 0) return 64f;
            Ui.Set(timedInfo, TimedSites.ClockLine(pc));
            float rw = pageW - 8f, y = 40f;
            for (int i = 0; i < timedRows.Count; i++)
            {
                TimedRow r = timedRows[i];
                bool on = i < rows.Count;
                Ui.SetActive(r.Rt, on);
                if (!on) continue;
                TimedSiteRow d = rows[i];
                r.State.Set(d.Open ? "OPEN" : "SHUT", d.Open ? Palette.Ok : Palette.TextFaint);
                Ui.Set(r.When, d.When);
                Ui.SetFit(r.Title, d.Site.Title, rw - 4f - r.When.preferredWidth - 10f - 50f);
                Ui.Tint(r.Title, UiTheme.C(d.Open ? Palette.Text : Palette.TextDim));
                Ui.Tint(r.When, UiTheme.C(d.ChangesSoon ? Palette.Caution : Palette.TextDim));
                Ui.Place(r.Rt, 0f, y, rw, 20f);
                y += 22f;
            }
            return y + 8f;
        }

        void RefreshSites()
        {
            VisitedSites v = data.Visited;
            bool cue = data.OwnsKeyCue;
            float t0 = RefreshTimed();
            Ui.Place(siteSummary.rectTransform, 2f, t0, pageW - 4f, 22f);
            Ui.Set(siteSummary, AssistantText.SitesSummary(v.Count, v.KeyCueCount, cue));
            string hint = cue ? "KEY: the key cue showed a key on this site." : "Own the key cue (shadow market) and the sites where it lights up are marked here.";
            Ui.Set(siteHint, hint);
            float hh = Mathf.Max(16f, siteHint.preferredHeight);
            Ui.Place(siteHint.rectTransform, 2f, t0 + 24f, pageW - 4f, hh);
            float top = t0 + 24f + hh + 6f;
            Ui.Place(ScrollHost, 0f, top, pageW, pageH - top);
            float y = 0f;
            int shown = 0;
            for (int i = 0; i < v.Count; i++)
            {
                // newest first
                VisitedSite s = v.Sites[v.Count - 1 - i];
                while (siteRows.Count <= i) siteRows.Add(NewSiteRow(siteRows.Count));
                SiteRow r = siteRows[i];
                Ui.SetActive(r.Rt, true);
                Ui.Place(r.Rt, 0f, y, pageW - 8f, 36f);
                r.Badge.SetActive(s.KeyCue);
                float tx = s.KeyCue ? 52f : 6f;
                Ui.SetFit(r.Title, s.Title.Length > 0 ? s.Title : s.Address, pageW - 8f - tx - 6f);
                Ui.Place(r.Title.rectTransform, tx, 1f, pageW - 8f - tx - 6f, 18f);
                Ui.SetFit(r.Address, s.Address, pageW - 8f - tx - 6f);
                Ui.Place(r.Address.rectTransform, tx, 18f, pageW - 8f - tx - 6f, 16f);
                y += 38f;
                shown++;
            }
            for (int i = shown; i < siteRows.Count; i++) Ui.SetActive(siteRows[i].Rt, false);
            Ui.SetActive(siteMore, v.Count == 0);
            if (v.Count == 0)
            {
                Ui.Set(siteMore, "No site opened yet. Sites you visit in the browser are listed here, newest first.");
                Ui.Place(siteMore.rectTransform, 2f, 2f, pageW - 12f, 36f);
                y = 40f;
            }
            if (Mathf.Abs(siteContent.sizeDelta.y - y) > 0.5f) siteContent.sizeDelta = new Vector2(siteContent.sizeDelta.x, y);
        }

        SiteRow NewSiteRow(int i)
        {
            var r = new SiteRow { Rt = Ui.Rect(siteContent, "Site" + i) };
            Image bg = Ui.Image(r.Rt, "Bg", UiTheme.Panel(5), UiTheme.C(Palette.GlassLight));
            Ui.Fill(bg.rectTransform);
            r.Badge = new UBadge(r.Rt, "KEY", Palette.Caution, 6f, 9f, 40f, 18f, 12);
            r.Title = Ui.Text(r.Rt, "Title", "", 14, UiTheme.C(Palette.Text), TextAnchor.MiddleLeft);
            r.Title.horizontalOverflow = HorizontalWrapMode.Overflow;
            r.Address = Ui.Text(r.Rt, "Address", "", 13, UiTheme.C(Palette.TextDim), TextAnchor.MiddleLeft, FontRole.Mono);
            r.Address.horizontalOverflow = HorizontalWrapMode.Overflow;
            return r;
        }

        void RefreshWifi()
        {
            PcState pc = data.Pc;
            Ui.Set(netLine, AssistantText.Network(pc));
            TraceView t = AssistantText.Trace(pc);
            UiColor c = t.Counting && t.Level == 0 ? Palette.Ok : t.Level == 0 ? Palette.TextDim : Palette.Level(t.Level);
            Ui.Set(traceHead, t.Head);
            traceHead.fontSize = t.Counting ? TextSize.Floor(30, true) : TextSize.Floor(16, true);
            Ui.Tint(traceHead, UiTheme.C(t.Level == 3 && !UiMotion.Blink(Time.unscaledTime, 1.5f) && !t.Counting ? Palette.Warn : c));
            Ui.Set(traceDetail, t.Detail);
            Ui.SetActive(traceDetail, t.Detail.Length > 0);
            bool bar = t.Counting && pc.TraceFullSeconds > 0;
            Ui.SetActive(traceBar, bar);
            if (bar)
            {
                float frac = Mathf.Clamp01((float)pc.TraceSecondsLeft / pc.TraceFullSeconds);
                Ui.Place(traceBar.rectTransform, 2f, 168f, Mathf.Max(2f, (pageW - 4f) * frac), 6f);
                Ui.Tint(traceBar, UiTheme.C(c));
            }
            wifiFilter.SetText(wifiOnlyVisible ? "Showing: in range now" : "Showing: all networks");
            // The network list is read from the game once a second (it changes when a network is cracked, goes offline or the dongle moves).
            if (Time.unscaledTime - wifiAt >= 1f)
            {
                wifiAt = Time.unscaledTime;
                try
                {
                    data.RefreshWifi();
                }
                catch (System.Exception e)
                {
                    if (wifiErrors++ < 3) MpLog.Warn("assistant: could not read the wifi list: " + e.Message);
                }
                wifiList.Set(WifiGuide.Build(data.Wifi, wifiOnlyVisible));
            }
        }

        void RefreshThreats()
        {
            try
            {
                data.RefreshLucas();
            }
            catch (System.Exception ex)
            {
                if (threatErrors++ < 3) MpLog.Warn("assistant: could not read Lucas's numbers: " + ex.Message);
            }
            threatList.Set(ThreatGuide.Build(data.Leet, data.Lucas, data.Live));
        }

        void RefreshTenants()
        {
            data.RefreshTenants();
            string q = tenantSearch.text ?? "";
            Ui.Set(tenantSummary, TenantBook.Summary(data.Tenants, q, CountMatching(q)));
            if (q == tenantQuery && data.Tenants.Count == tenantCount && tenantList.Shown.Count > 0) return;
            tenantQuery = q;
            tenantCount = data.Tenants.Count;
            tenantList.Set(TenantBook.Build(data.Tenants, q));
        }

        int CountMatching(string q)
        {
            int n = 0;
            foreach (TenantFact t in data.Tenants) if (TenantBook.Matches(t, q)) n++;
            return n;
        }

        void RefreshNotes()
        {
            bool has = notesRun.Length > 0;
            notesField.interactable = has;
            Text ph = (Text)notesField.placeholder;
            Ui.Set(ph, has ? "Your notes for this run: sites, passwords, anything. Saved in a file of our own, never in the game's save."
                : "Notes are kept per run: start or continue a game first.");
            string status;
            if (!has) status = "";
            else if (notes.LastError != null) status = notes.LastError;
            else if (notes.Dirty) status = "saving...";
            else status = "saved as " + System.IO.Path.GetFileName(notes.FilePath) + " in the mod's data folder";
            Ui.Set(notesStatus, status);
            Ui.Tint(notesStatus, UiTheme.C(notes.LastError != null ? Palette.Warn : Palette.TextDim));
        }
    }
}
