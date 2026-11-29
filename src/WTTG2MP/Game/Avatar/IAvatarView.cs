using UnityEngine;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Game.Avatar
{
    /// <summary>
    /// What shows the other player: the game-model body (<see cref="PlayerModel"/>) or, when no model can be built, the
    /// primitive ghost of M1 (<see cref="GhostAvatar"/>).
    /// </summary>
    internal interface IAvatarView
    {
        GameObject Root { get; }
        /// <summary>"model" or "ghost", for the log and the smoke.</summary>
        string Kind { get; }
        bool Visible { get; }
        Vector3 HeadPosition { get; }
        void SetName(string playerName);
        void SetVisible(bool visible);
        void Apply(PoseSample pose);

        /// <summary>Hides the name tag (on security camera pictures a CCTV picture has no name tags; decisions R86).</summary>
        void SetLabelHidden(bool hidden);

        /// <summary>
        /// The face's box (centre, rotation, half sizes in metres) for the security cameras' privacy blur; false while
        /// nothing is shown.
        /// </summary>
        bool FaceBox(out Vector3 center, out Quaternion rotation, out Vector3 half);
    }
}
