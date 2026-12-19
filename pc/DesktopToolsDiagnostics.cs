using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace FernSperre
{
    static partial class DesktopTools
    {
        // At most one outstanding read per provider, even if a driver stops responding.
        sealed class Probe<T>
        {
            readonly Func<T> read;
            readonly int seconds;
            readonly Stopwatch age = new Stopwatch();
            Task<T> current;

            internal Probe(Func<T> read, int seconds)
            {
                this.read = read;
                this.seconds = seconds;
            }

            internal Task<T> Start()
            {
                lock (age)
                {
                    if (current == null || (current.IsCompleted && age.Elapsed.TotalSeconds >= seconds))
                    {
                        age.Restart();
                        current = Task.Run(() =>
                        {
                            try { return read(); }
                            catch (Exception) { return default(T); }
                        });
                    }
                    return current;
                }
            }

            internal T Read(int timeout)
            {
                Task<T> task = Start();
                return task.Wait(timeout) ? task.Result : default(T);
            }
        }

        static dynamic Com(string progId)
        {
            return Activator.CreateInstance(Type.GetTypeFromProgID(progId, true));
        }

        // All namespaces, queries and properties are constants controlled by this assembly.
        static void Query(string path, string query, Action<object> consume)
        {
            try
            {
                dynamic locator = Com("WbemScripting.SWbemLocator");
                dynamic service = locator.ConnectServer(".", path);
                dynamic results = service.ExecQuery(query, "WQL", 48); // forward only, return immediately
                foreach (object row in results)
                {
                    try { consume(row); }
                    catch (Exception) { } // Missing or malformed optional field.
                    finally { Marshal.ReleaseComObject(row); }
                }
            }
            catch (Exception) { } // Missing provider or unavailable to standard users.
        }

        static object Field(object row, string property)
        {
            object value = ((dynamic)row).Properties_.Item(property).Value;
            if (value == null || value == DBNull.Value) throw new InvalidOperationException();
            return value;
        }

        internal static string Health(int status)
        {
            switch (status)
            {
                case 0: return "Fehlerfrei";
                case 1: return "Warnung";
                case 2: return "Fehler";
                default: return "Unbekannt";
            }
        }

        static Dictionary<string, object> ReadSensors()
        {
            var temperatures = new List<object>();
            var fans = new List<object>();
            var health = new List<object>();
            Action<string, double> temperature = (name, value) =>
            {
                if (temperatures.Count < 64 && value > -50 && value < 170)
                    temperatures.Add(Json.Obj("name", name, "celsius", Math.Round(value, 1)));
            };
            // Use existing monitor providers when installed. Never start or install one.
            foreach (string path in new[] { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" })
            {
                Query(path, "SELECT Name,SensorType,Value FROM Sensor WHERE SensorType='Temperature' OR SensorType='Fan'", row =>
                {
                    string name = (string)Field(row, "Name");
                    double value = Convert.ToDouble(Field(row, "Value"));
                    if ((string)Field(row, "SensorType") == "Temperature") temperature(name, value);
                    else if (fans.Count < 64 && value >= 0 && value <= 100000)
                        fans.Add(Json.Obj("name", name, "rpm", Math.Round(value)));
                });
                if (temperatures.Count > 0 || fans.Count > 0) break;
            }
            Query(@"root\wmi", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature",
                row => temperature("ACPI-Zone " + (temperatures.Count + 1), Convert.ToDouble(Field(row, "CurrentTemperature")) / 10 - 273.15));

            const string storage = @"root\Microsoft\Windows\Storage";
            Query(storage, "SELECT DeviceId,HealthStatus FROM MSFT_PhysicalDisk", row =>
            {
                if (health.Count < 64)
                    health.Add(Json.Obj("name", "Datenträger " + Field(row, "DeviceId"),
                        "status", Health(Convert.ToInt32(Field(row, "HealthStatus")))));
            });
            Query(storage, "SELECT DeviceId,Temperature FROM MSFT_StorageReliabilityCounter", row =>
            {
                double value = Convert.ToDouble(Field(row, "Temperature"));
                if (value > 0) temperature("Datenträger " + Field(row, "DeviceId"), value);
            });
            return Json.Ok("temperatures", temperatures, "fans", fans, "health", health);
        }

        static readonly Probe<Dictionary<string, object>> sensors =
            new Probe<Dictionary<string, object>>(ReadSensors, 5);

        static Dictionary<string, object> Sensors()
        {
            return sensors.Read(2500) ?? Json.Ok("temperatures", new object[0], "fans", new object[0], "health", new object[0]);
        }

        static Dictionary<string, object> ReadUpdates()
        {
            string last = null;
            bool? reboot = null;
            int? pending = null;
            var titles = new List<string>();
            try { reboot = (bool)Com("Microsoft.Update.SystemInfo").RebootRequired; }
            catch (Exception) { }
            try
            {
                DateTime date = (DateTime)Com("Microsoft.Update.AutoUpdate").Results.LastSearchSuccessDate;
                if (date.Year > 1900)
                    last = DateTime.SpecifyKind(date, DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy HH:mm");
            }
            catch (Exception) { }
            try
            {
                dynamic searcher = Com("Microsoft.Update.Session").CreateUpdateSearcher();
                searcher.Online = false;
                dynamic result = searcher.Search("IsInstalled=0 and IsHidden=0");
                if ((int)result.ResultCode == 2) // orcSucceeded, no partial result
                {
                    dynamic items = result.Updates;
                    pending = (int)items.Count;
                    for (int i = 0; i < Math.Min(pending.Value, 12); i++)
                        titles.Add((string)items.Item(i).Title);
                }
            }
            catch (Exception) { }
            return Json.Ok("lastSearch", last, "reboot", reboot, "pending", pending, "titles", titles);
        }

        static readonly Probe<Dictionary<string, object>> updates =
            new Probe<Dictionary<string, object>>(ReadUpdates, 60);

        static Dictionary<string, object> Updates()
        {
            return updates.Read(3000) ?? Json.Ok("lastSearch", null, "reboot", null, "pending", null, "titles", new string[0]);
        }
    }
}
