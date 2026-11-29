using UnityEngine;
using WTTG2MP.Core.Avatar;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Game.Avatar
{
    /// <summary>
    /// Feeds received AvatarState samples into the interpolation buffer and drives the other player's avatar: the game-model
    /// body (<see cref="PlayerModel"/>, decisions R84) or, when it cannot be built or is switched off, the primitive ghost.
    /// Every avatar is registered for the security cameras' face blur.
    /// </summary>
    internal sealed class GhostManager
    {
        /// <summary>No sample for this long = the peer is not in a live world; hide the ghost.</summary>
        public const double StaleAfter = 3.0;

        readonly InterpolationBuffer buffer = new InterpolationBuffer { Delay = 0.1, SnapDistance = 3f };
        IAvatarView ghost;
        double lastSampleAt = -100;
        PoseSample lastPose;
        bool hasPose;

        public int SamplesReceived { get; private set; }
        public int SamplesApplied { get; private set; }
        public IAvatarView Ghost { get { return Live(); } }
        /// <summary>Why the last avatar is the primitive ghost (null when it is the model).</summary>
        public string FallbackReason { get; private set; }

        /// <summary>
        /// The avatar, or null once Unity destroyed it (it lives in the game scene and dies with it; through the interface a
        /// destroyed object is not null for C#, only for Unity's own comparison).
        /// </summary>
        IAvatarView Live()
        {
            if (ghost != null && (ghost as Object) == null)
            {
                FaceBlurRenderer.Unregister(ghost);
                ghost = null;
            }
            return ghost;
        }

        public void OnAvatar(AvatarStateMsg m, double now)
        {
            SamplesReceived++;
            lastSampleAt = now;
            buffer.Add(new PoseSample
            {
                Time = m.Time,
                Body = m.Body,
                Head = m.Head,
                Yaw = m.Yaw,
                Pitch = m.Pitch,
                Location = m.Location,
                PlayerState = m.PlayerState,
                ControllerState = m.ControllerState,
                FlashlightOn = m.FlashlightOn,
            }, now);
        }

        /// <param name="peerIsHost">The avatar shows the host (the hacker's look) or the guest (the guard's).</param>
        /// <summary>Mode A (M6): the guard is down or respawning (not in the world): the host shows no guard.</summary>
        public bool Hidden { get; set; }

        public void Update(double now, bool sessionLive, string peerName, bool peerIsHost)
        {
            Prewarm(sessionLive, peerIsHost);
            bool want = sessionLive && GameBridge.Phase == GamePhase.Live && now - lastSampleAt < StaleAfter && !Hidden;
            if (!want)
            {
                if (Live() != null) ghost.SetVisible(false);
                if (!sessionLive || GameBridge.Phase != GamePhase.Live) Destroy();
                return;
            }
            if (Live() == null) ghost = Create(peerName, peerIsHost);
            ghost.SetVisible(true);
            ghost.SetName(peerName);
            // the operator sees the other player only through security cameras: no name tag on a CCTV picture
            Plugin pl = Plugin.Instance;
            FaceBlurRenderer.LabelsHidden = pl != null && pl.OperatorGuest != null && pl.OperatorGuest.Engaged;
            ghost.SetLabelHidden(FaceBlurRenderer.LabelsHidden);
            PoseSample pose;
            if (buffer.TrySample(now, out pose))
            {
                ghost.Apply(pose);
                SamplesApplied++;
                lastPose = pose;
                hasPose = true;
            }
        }

        /// <summary>
        /// The other player's head where this side shows it (the guard's on the host in mode A: the doors' auto-close and the
        /// reach of a placed sensor measure it), while that player is in a live world.
        /// </summary>
        public bool TryPeerHead(out Core.Interp.Vec3 head)
        {
            head = lastPose.Head;
            return hasPose && Live() != null && MpSession.Now - lastSampleAt < StaleAfter;
        }

        bool warmed;

        /// <summary>Once per live world of a session: the other player's look is recoloured before that player first shows up.</summary>
        void Prewarm(bool sessionLive, bool peerIsHost)
        {
            if (GameBridge.Phase != GamePhase.Live)
            {
                warmed = false;
                return;
            }
            if (warmed || !sessionLive) return;
            warmed = true;
            Plugin p = Plugin.Instance;
            if (p == null || !p.Cfg.PlayerModel.Value) return;
            // the operator (mode E) is never seen, so the hacker has nobody to warm for
            if (!peerIsHost && (p.Session.Mode == ModeId.Operator || p.Session.Mode == ModeId.Director)) return;
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                LookId look = PlayerLooks.ForPlayer(peerIsHost);
                if (PlayerModel.Prewarm(p.Cfg.Look(look))) MpLog.Info("player model: the " + look + " look is ready (" + watch.ElapsedMilliseconds + " ms)");
            }
            catch (System.Exception e)
            {
                MpLog.Warn("player model: could not prepare the look: " + e.Message);
            }
        }

        IAvatarView Create(string peerName, bool peerIsHost)
        {
            Plugin p = Plugin.Instance;
            FaceBlurRenderer.Enabled = p == null || p.Cfg.FaceBlur.Value;
            IAvatarView v = null;
            FallbackReason = null;
            if (p == null || p.Cfg.PlayerModel.Value)
            {
                LookId look = PlayerLooks.ForPlayer(peerIsHost);
                v = PlayerModel.TryCreate(peerName, p != null ? p.Cfg.Look(look) : (look == LookId.Hacker ? PlayerLooks.Hacker() : PlayerLooks.Guard()));
                if (v == null) FallbackReason = PlayerModel.LastProblem ?? "unknown";
            }
            else FallbackReason = "switched off ([PlayerModel] Enabled = false)";
            if (v == null)
            {
                v = GhostAvatar.Create(peerName);
                MpLog.Info("ghost created for " + peerName + " (shader " + GhostAvatar.ShaderUsed + "; no player model: " + FallbackReason + ")");
            }
            FaceBlurRenderer.Register(v);
            return v;
        }

        public void Reset()
        {
            buffer.Clear();
            lastSampleAt = -100;
            hasPose = false;
            Destroy();
        }

        void Destroy()
        {
            if (Live() != null)
            {
                FaceBlurRenderer.Unregister(ghost);
                Object.Destroy(ghost.Root);
            }
            ghost = null;
        }
    }
}
