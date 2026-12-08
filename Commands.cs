using System;
using System.Linq;
using Alta.Console;
using MelonLoader;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// Server console commands. Only people who can reach the server console (its owner and admins) can run them,
    /// which is what makes the skill admin-given.
    /// </summary>
    [Module("judgement", "Judgement Arrow: give or take the storm-calling arrow skill")]
    internal static class Commands
    {
        internal static void Register()
        {
            try
            {
                CommandService.CommandCollection.Collect(typeof(Commands).Assembly);
                Core.Log.Msg("Console commands ready: judgement grant <player>, judgement revoke <player>, judgement list, judgement test <player>.");
            }
            catch (Exception e)
            {
                MelonLogger.Warning("The judgement console commands could not be added: " + e.Message);
            }
        }

        [Command("grant", "Gives a player the Judgement Arrow skill (kept across restarts)")]
        [Alias("give")]
        private static string Grant(Player player)
        {
            if (player?.UserInfo == null) return "No such player online.";
            bool isNew = Core.Granted.Add(player.UserInfo.Identifier, player.UserInfo.Username);
            return isNew
                ? $"{player.UserInfo.Username} now has the Judgement Arrow. A full-draw shot calls the storm ({Core.Cooldown.Value:0}s cooldown)."
                : $"{player.UserInfo.Username} already had the Judgement Arrow.";
        }

        [Command("revoke", "Takes the Judgement Arrow skill from a player who is online")]
        [Alias("take")]
        private static string Revoke(Player player)
        {
            if (player?.UserInfo == null) return "No such player online. For an offline player use: judgement revoke-name <name>";
            return Core.Granted.Remove(player.UserInfo.Identifier)
                ? $"{player.UserInfo.Username} no longer has the Judgement Arrow."
                : $"{player.UserInfo.Username} didn't have the Judgement Arrow.";
        }

        [Command("revoke-name", "Takes the skill from a player by name (works when they're offline)")]
        private static string RevokeName(string name)
        {
            var removed = Core.Granted.RemoveByName(name ?? "");
            return removed.Count > 0 ? "Took the Judgement Arrow from " + string.Join(", ", removed.ToArray()) + "." : "Nobody called '" + name + "' has it. See: judgement list";
        }

        [Command("list", "Lists the players who have the Judgement Arrow skill")]
        private static string List()
        {
            var all = Core.Granted.All.ToList();
            if (all.Count == 0) return "Nobody has the Judgement Arrow. Give it with: judgement grant <player>";
            return "Judgement Arrow (" + all.Count + "): " + string.Join(", ", all.Select(p => $"{p.Value} ({p.Key})").ToArray());
        }

        [Command("test", "Calls a storm 25 m in front of a player, high in the air, as if they'd shot it (no bow needed, no cooldown)")]
        private static string Test(Player player)
        {
            if (player?.PlayerController == null) return "No such player online (or they haven't loaded in yet).";
            Transform head = player.PlayerController.Head;
            Vector3 eye = head != null ? head.position : player.PlayerController.transform.position + Vector3.up * 1.6f;
            Vector3 forward = head != null ? head.forward : player.PlayerController.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            Vector3 at = eye + forward.normalized * 25f + Vector3.up * 10f;
            string why = ArrowWatch.CallStorm(at, player, "test command");
            return why ?? $"Storm called 25 m in front of {player.UserInfo?.Username}.";
        }
    }
}
