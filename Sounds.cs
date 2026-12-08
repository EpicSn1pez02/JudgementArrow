using System;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// The game's own sounds (Wwise) for the storm (client). Sounds made in code go through <see cref="ModAudio"/>.
    /// </summary>
    internal static class Sounds
    {
        private static GameObject emitter;

        /// <summary>
        /// Plays a game sound. <paramref name="near"/> puts it at most 14 m from you, in the storm's direction, so a storm
        /// 40 m up still sounds big (game sounds fade out over short distances).
        /// </summary>
        public static void Wwise(SoundEffect sound, Vector3 at, bool near = true)
        {
            try
            {
                if (emitter == null)
                {
                    emitter = new GameObject("Judgement Sound Emitter");
                    UnityEngine.Object.DontDestroyOnLoad(emitter);
                }
                Vector3 p = near ? Near(at, 14f) : at;
                emitter.transform.position = p;
                sound.Resolve(emitter)?.PlayAtPosition(p);
            }
            catch (Exception e)
            {
                if (Core.Verbose.Value) Core.Log.Warning($"Couldn't play {sound}: {e.Message}");
            }
        }

        public static Vector3 Near(Vector3 at, float within)
        {
            Vector3 cam = Cam.Position;
            Vector3 d = at - cam;
            return d.magnitude <= within ? at : cam + d.normalized * within;
        }
    }
}
