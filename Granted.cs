using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MelonLoader;

namespace JudgementArrow
{
    /// <summary>
    /// Who has the skill (server). Kept by account id, with the name for reading, in UserData/JudgementArrow/granted.txt
    /// (one "id name" per line), so it survives restarts and name changes.
    /// </summary>
    internal sealed class Granted
    {
        private readonly string file;
        private readonly MelonLogger.Instance log;
        private readonly Dictionary<int, string> players = new Dictionary<int, string>();

        public Granted(string folder, MelonLogger.Instance log)
        {
            this.log = log;
            file = Path.Combine(folder, "granted.txt");
            try
            {
                Directory.CreateDirectory(folder);
                if (!File.Exists(file)) return;
                foreach (string line in File.ReadAllLines(file))
                {
                    string s = line.Trim();
                    if (s.Length == 0 || s.StartsWith("#")) continue;
                    int space = s.IndexOf(' ');
                    string idText = space > 0 ? s.Substring(0, space) : s;
                    if (int.TryParse(idText, out int id)) players[id] = space > 0 ? s.Substring(space + 1).Trim() : "";
                }
                log.Msg($"{players.Count} player(s) have the Judgement Arrow skill.");
            }
            catch (Exception e)
            {
                log.Error("Couldn't read " + file + ": " + e.Message);
            }
        }

        public bool Has(int id) => players.ContainsKey(id);

        public IEnumerable<KeyValuePair<int, string>> All => players.OrderBy(p => p.Value);

        public bool Add(int id, string name)
        {
            bool isNew = !players.ContainsKey(id);
            players[id] = name ?? "";
            Save();
            return isNew;
        }

        public bool Remove(int id)
        {
            bool had = players.Remove(id);
            if (had) Save();
            return had;
        }

        /// <summary>Removes by name (for players who are offline), case ignored. Returns the names removed.</summary>
        public List<string> RemoveByName(string name)
        {
            var ids = players.Where(p => string.Equals(p.Value, name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key).ToList();
            var names = ids.Select(i => players[i]).ToList();
            foreach (int i in ids) players.Remove(i);
            if (ids.Count > 0) Save();
            return names;
        }

        private void Save()
        {
            try
            {
                var lines = new List<string> { "# Players with the Judgement Arrow skill: account id, then name. Use the 'judgement' console commands to change." };
                lines.AddRange(players.Select(p => p.Key + " " + p.Value));
                File.WriteAllLines(file, lines.ToArray());
            }
            catch (Exception e)
            {
                log.Error("Couldn't save " + file + ": " + e.Message);
            }
        }
    }
}
