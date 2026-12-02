using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CoursePilot
{
    internal sealed class EnvironmentPreferences
    {
        public string Place { get; set; }
        public string Room { get; set; }
        public string Dorm { get; set; }

        internal string CurrentChoice() { return Place == "dorm" ? Dorm : Room; }
        internal string PlaceName() { return Place == "dorm" ? "宿舍" : "机房"; }

        internal static EnvironmentPreferences Load(string directory)
        {
            var defaults = new EnvironmentPreferences { Place = "room", Room = "auto", Dorm = "auto" };
            try
            {
                string path = Path.Combine(directory, "python-environments.json");
                if (File.Exists(path))
                {
                    var saved = new JavaScriptSerializer().Deserialize<EnvironmentPreferences>(File.ReadAllText(path));
                    if (saved == null) return defaults;
                    saved.Place = saved.Place == "dorm" ? "dorm" : "room";
                    saved.Room = Choice(saved.Room); saved.Dorm = Choice(saved.Dorm);
                    return saved;
                }
                string prior = Path.Combine(directory, "python-choice.txt");
                if (File.Exists(prior)) defaults.Room = defaults.Dorm = Choice(File.ReadAllText(prior));
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { } catch (InvalidOperationException) { }
            return defaults;
        }
        private static string Choice(string value)
        {
            value = (value ?? "").Trim();
            return value == "bundled" || (value.Length > 0 && Path.IsPathRooted(value)) ? value : "auto";
        }
        internal void Save(string directory)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "python-environments.json");
            string temp = Path.Combine(directory, "env-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else
                {
                    try { File.Move(temp, path); }
                    catch (IOException) { if (!File.Exists(path)) throw; File.Replace(temp, path, null); }
                }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
