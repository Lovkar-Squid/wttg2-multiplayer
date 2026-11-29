using System;
using System.Collections.Generic;
using WTTG2MP.Core.Director;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Modes.Director
{
    /// <summary>
    /// Host side of mode B "Director" (plan M7): the hacker plays a normal run; the director's cards come in as requests and go
    /// through the <see cref="DirectorEngine"/> (Core <see cref="DirectorRun"/>: budget on the run clock, gates, respites, traps; the
    /// cheats' entry points, R72). "Director only" holds the game's own threats with the R73 hold under its own flag while a
    /// director is connected or may still resume, and for good no more once his slot is lost (a run nobody directs is the game's
    /// own). The hacker sees the game's own tells, the cue before a deadly card and the summary card at the end; the deck, the
    /// budget and the traps stay on the director's screen. Auto mode (0.13.2): the director's request switches the Core
    /// <see cref="DirectorRobot"/> on; it plays through the same <see cref="DirectorRun.Play"/> and validation as a human.
    /// Since mode D step 3 this is a thin wrapper: the engine was moved out with no change in behaviour (mode D runs one in each world).
    /// </summary>
    internal sealed class DirectorHost
    {
        readonly DirectorEngine engine;

        /// <summary>Smoke: the hacker's location and "at the PC" for the triggers (the game rewrites PlayerLocation every frame).</summary>
        public static PLAYER_LOCATION? ForceLocation { get { return DirectorEngine.ForceLocation; } set { DirectorEngine.ForceLocation = value; } }
        public static bool? ForceAtPc { get { return DirectorEngine.ForceAtPc; } set { DirectorEngine.ForceAtPc = value; } }
        /// <summary>Smoke: the next card's game call reports a refusal (the refund path of a refusal by the game).</summary>
        public static bool SmokeFailNext { get { return DirectorEngine.SmokeFailNext; } set { DirectorEngine.SmokeFailNext = value; } }
        /// <summary>Smoke: the robot's seed (a repeatable robot; the smoke sets its pace and cards on <see cref="Robot"/>).</summary>
        public static int? SmokeRobotSeed { get { return DirectorEngine.SmokeRobotSeed; } set { DirectorEngine.SmokeRobotSeed = value; } }

        public DirectorHost(HostToasts toasts, Func<DirectorSettings> settings)
        {
            MpSession s = null;
            var link = new PeerLink
            {
                Connected = () => s != null && s.Host != null && s.Host.HasGuest,
                Ready = () => s != null && s.Host != null && s.Host.HasGuest && s.Host.GuestReady,
                Gone = () => s != null && s.Host != null && s.Host.State == HostState.Listening,
                Name = () => Plugin.Instance.Session.PeerName ?? "",
                Send = m => s != null && s.Host != null && s.Host.Send(m),
            };
            session = v => s = v;
            engine = new DirectorEngine(toasts, settings, link, new EngineOptions());
        }

        readonly Action<MpSession> session;

        public DirectorEngine Engine { get { return engine; } }
        public DirectorRun Run { get { return engine.Run; } }
        public double RunNow { get { return engine.RunNow; } }
        public DirectorSummary LastSummary { get { return engine.LastSummary; } }
        public bool Holding { get { return engine.Holding; } }
        public bool HoldLifted { get { return engine.HoldLifted; } }
        public int Plays { get { return engine.Plays; } }
        public DirectorRobot Robot { get { return engine.Robot; } }
        public int RobotPlays { get { return engine.RobotPlays; } }
        public int AutoRequests { get { return engine.AutoRequests; } }
        public int Refused { get { return engine.Refused; } }
        public int StatesSent { get { return engine.StatesSent; } }
        public int EventsSent { get { return engine.EventsSent; } }
        public int CuesShown { get { return engine.CuesShown; } }
        public int Fired { get { return engine.Fired; } }
        public string LastLine { get { return engine.LastLine; } }
        public List<string> Lines { get { return engine.Lines; } }

        /// <summary>The director's world is live (also after a resume): send the whole state again.</summary>
        public void OnGuestReady()
        {
            engine.OnPeerReady();
        }

        public void Handle(IMessage msg)
        {
            engine.Handle(msg);
        }

        /// <summary>Smoke: points on top of the budget (the run does not wait for points).</summary>
        public void SmokeTopUp(int points)
        {
            engine.SmokeTopUp(points);
        }

        public void Update(MpSession s, HostWorldSync sync, OperatorHost oh)
        {
            session(s);
            bool mode = s.Role == Role.Host && s.Host != null && s.Mode == ModeId.Director;
            bool live = mode && GameBridge.Phase == GamePhase.Live && sync.HasWorld;
            engine.Update(new EngineFrame
            {
                On = live,
                Paused = live && DirectorEngine.GamePaused,
                Died = live && oh.Threats.HostDied,
                KillReason = live ? oh.Threats.KillReason : null,
                World = live ? sync.Current : null,
            });
        }
    }
}
