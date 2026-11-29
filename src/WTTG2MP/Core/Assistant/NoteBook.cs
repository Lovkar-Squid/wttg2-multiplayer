using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace WTTG2MP.Core.Assistant
{
    /// <summary>
    /// The Assistant panel's notes: one free text per run, kept in a file of our own (assistant-notes-ID.txt in the mod's
    /// data folder, never in the game's save). A run is told apart by <see cref="RunId"/>, a short hash of the world's
    /// keys, which the game keeps in its save: the same run finds its notes again after a continue, a new game starts empty.
    /// Edits are written <see cref="SaveDelay"/> seconds after the last one (and on <see cref="Flush"/>).
    /// </summary>
    public sealed class NoteBook
    {
        public const int MaxChars = 6000;
        public const double SaveDelay = 1.0;

        readonly string folder;
        string path;
        string text = "";
        bool dirty;
        double editedAt;

        public NoteBook(string folder) { this.folder = folder; }

        public string Text { get { return text; } }
        public string FilePath { get { return path; } }
        public bool Dirty { get { return dirty; } }
        public int Saves { get; private set; }
        public string LastError { get; private set; }

        /// <summary>A short hash of the world's keys: the same keys (the same run) give the same id; "" when there are none.</summary>
        public static string RunId(IEnumerable<string> keys)
        {
            if (keys == null) return "";
            var sb = new StringBuilder();
            foreach (string k in keys) if (!string.IsNullOrEmpty(k)) sb.Append(k).Append('|');
            if (sb.Length == 0) return "";
            using (MD5 md5 = MD5.Create())
            {
                byte[] h = md5.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                var hex = new StringBuilder();
                for (int i = 0; i < 6; i++) hex.Append(h[i].ToString("x2"));
                return hex.ToString();
            }
        }

        /// <summary>"assistant-notes-ID.txt" with the id cut down to letters, digits, '-' and '_' ("" for an empty id).</summary>
        public static string FileName(string runId)
        {
            if (string.IsNullOrEmpty(runId)) return "";
            var sb = new StringBuilder();
            foreach (char c in runId)
            {
                if (sb.Length >= 40) break;
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_') sb.Append(c);
            }
            return sb.Length == 0 ? "" : "assistant-notes-" + sb + ".txt";
        }

        /// <summary>Switches to the notes of <paramref name="runId"/> (the open ones are written first). "" = no run: no file.</summary>
        public void Open(string runId)
        {
            Flush();
            string name = FileName(runId);
            path = name.Length == 0 ? null : System.IO.Path.Combine(folder, name);
            text = "";
            dirty = false;
            LastError = null;
            if (path == null || !File.Exists(path)) return;
            try
            {
                text = Clamp(Normalize(File.ReadAllText(path, Encoding.UTF8)));
            }
            catch (IOException e)
            {
                LastError = "could not read the notes: " + e.Message;
            }
            catch (UnauthorizedAccessException e)
            {
                LastError = "could not read the notes: " + e.Message;
            }
        }

        /// <summary>The user edited the text (cut to <see cref="MaxChars"/>); written after <see cref="SaveDelay"/>.</summary>
        public void Set(string value, double now)
        {
            string v = Clamp(Normalize(value));
            if (v == text) return;
            text = v;
            dirty = true;
            editedAt = now;
        }

        public void Tick(double now)
        {
            if (dirty && now - editedAt >= SaveDelay) Flush();
        }

        /// <summary>Writes the notes now when they changed; false when there was nothing to write or the write failed.</summary>
        public bool Flush()
        {
            if (!dirty) return false;
            if (path == null)
            {
                dirty = false;
                return false;
            }
            try
            {
                Directory.CreateDirectory(folder);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                dirty = false;
                Saves++;
                LastError = null;
                return true;
            }
            catch (IOException e)
            {
                LastError = "could not save the notes: " + e.Message;
            }
            catch (UnauthorizedAccessException e)
            {
                LastError = "could not save the notes: " + e.Message;
            }
            return false;
        }

        static string Normalize(string s) { return (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n'); }

        static string Clamp(string s) { return s.Length > MaxChars ? s.Substring(0, MaxChars) : s; }
    }
}
