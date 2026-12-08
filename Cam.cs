using UnityEngine;

namespace JudgementArrow
{
    /// <summary>Where the player's view is (the main camera, else their head).</summary>
    internal static class Cam
    {
        public static Vector3 Position
        {
            get
            {
                Camera c = Camera.main;
                if (c != null) return c.transform.position;
                Transform head = Player.Current?.PlayerController?.Head;
                return head != null ? head.position : Vector3.zero;
            }
        }

        public static Vector3 Up
        {
            get
            {
                Camera c = Camera.main;
                return c != null ? c.transform.up : Vector3.up;
            }
        }
    }
}
