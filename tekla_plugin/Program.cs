using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Tekla.Structures;
using Tekla.Structures.Geometry3d;
using Tekla.Structures.Model;

namespace tekla_plugin
{
    class Program
    {
        const string D2AiIdProperty = "D2AI_ID";

        static void Main(string[] args)
        {
            Console.WriteLine("=================================");
            Console.WriteLine("TeklaD2AI Started");
            Console.WriteLine("=================================");

            Model model = new Model();
            if (!model.GetConnectionStatus())
            {
                Console.WriteLine("ERROR: Tekla not connected.");
                Environment.ExitCode = 2;
                return;
            }

            string projectRoot = GetProjectRoot();
            string inputPath = Path.Combine(projectRoot, "output_json", "beam.json");

            if (!File.Exists(inputPath))
            {
                Console.WriteLine($"ERROR: command JSON not found: {inputPath}");
                Environment.ExitCode = 3;
                return;
            }

            JObject root;
            try
            {
                root = JObject.Parse(File.ReadAllText(inputPath));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ERROR: invalid JSON: {ex.Message}");
                Environment.ExitCode = 4;
                return;
            }

            string action = (root["action"]?.ToString() ?? "create").ToLowerInvariant();
            Console.WriteLine($"ACTION: {action}");

            int changedCount = 0;

            try
            {
                if (action == "create")
                {
                    changedCount = CreateObjects(model, root["elements"] as JArray);
                }
                else if (action == "modify")
                {
                    changedCount = ModifyObject(model, root);
                }
                else if (action == "delete")
                {
                    changedCount = DeleteObject(model, root);
                }
                else
                {
                    Console.WriteLine($"ERROR: unsupported action: {action}");
                    Environment.ExitCode = 5;
                    return;
                }

                model.CommitChanges();
                Console.WriteLine($"TOTAL CHANGED: {changedCount}");

                ExportModel(model, projectRoot);
                Console.WriteLine("Process Completed.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"ERROR: {ex.Message}");
                Environment.ExitCode = 6;
            }
        }

        static string GetProjectRoot()
        {
            DirectoryInfo dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);

            // bin/Debug/net48 -> tekla_plugin -> project root
            for (int i = 0; i < 4 && dir.Parent != null; i++)
            {
                dir = dir.Parent;
            }

            return dir.FullName;
        }

        static int CreateObjects(Model model, JArray elements)
        {
            if (elements == null || elements.Count == 0)
            {
                throw new Exception("create action requires an elements array.");
            }

            int count = 0;
            foreach (JToken item in elements)
            {
                Beam beam = BuildBeam(item);
                string id = item["id"]?.ToString();

                if (!string.IsNullOrWhiteSpace(id))
                {
                    beam.SetUserProperty(D2AiIdProperty, id);
                }

                bool inserted = beam.Insert();
                Console.WriteLine($"CREATE {id ?? "(no id)"} = {inserted}");

                if (inserted)
                {
                    count++;
                }
            }

            return count;
        }

        static int ModifyObject(Model model, JObject root)
        {
            string target = root["target"]?.ToString();
            if (string.IsNullOrWhiteSpace(target))
            {
                throw new Exception("modify action requires target.");
            }

            Beam beam = FindBeam(model, target);
            if (beam == null)
            {
                throw new Exception($"target not found: {target}");
            }

            ApplyBeamUpdates(beam, root);
            bool modified = beam.Modify();
            Console.WriteLine($"MODIFY {target} = {modified}");
            return modified ? 1 : 0;
        }

        static int DeleteObject(Model model, JObject root)
        {
            string target = root["target"]?.ToString();
            if (string.IsNullOrWhiteSpace(target))
            {
                throw new Exception("delete action requires target.");
            }

            Beam beam = FindBeam(model, target);
            if (beam == null)
            {
                throw new Exception($"target not found: {target}");
            }

            bool deleted = beam.Delete();
            Console.WriteLine($"DELETE {target} = {deleted}");
            return deleted ? 1 : 0;
        }

        static Beam BuildBeam(JToken item)
        {
            string type = item["type"]?.ToString() ?? "beam";
            Beam beam = new Beam
            {
                StartPoint = ReadPoint(item["coordinates"]?["start"], "coordinates.start"),
                EndPoint = ReadPoint(item["coordinates"]?["end"], "coordinates.end"),
            };

            beam.Profile.ProfileString = item["profile"]?.ToString() ?? "D100";
            beam.Material.MaterialString = item["material"]?.ToString() ?? "Steel_Undefined";
            SetType(beam, type);

            return beam;
        }

        static void ApplyBeamUpdates(Beam beam, JToken item)
        {
            if (item["coordinates"]?["start"] != null)
            {
                beam.StartPoint = ReadPoint(item["coordinates"]["start"], "coordinates.start");
            }

            if (item["coordinates"]?["end"] != null)
            {
                beam.EndPoint = ReadPoint(item["coordinates"]["end"], "coordinates.end");
            }

            if (item["profile"] != null)
            {
                beam.Profile.ProfileString = item["profile"].ToString();
            }

            if (item["material"] != null)
            {
                beam.Material.MaterialString = item["material"].ToString();
            }

            if (item["type"] != null)
            {
                SetType(beam, item["type"].ToString());
            }
        }

        static void SetType(Beam beam, string type)
        {
            if ((type ?? "").ToLowerInvariant() == "column")
            {
                beam.Name = "COLUMN";
                beam.Class = "2";
            }
            else
            {
                beam.Name = "BEAM";
                beam.Class = "3";
            }
        }

        static Point ReadPoint(JToken token, string name)
        {
            if (token == null || token.Type != JTokenType.Array || token.Count() != 3)
            {
                throw new Exception($"{name} must be an array with 3 numbers.");
            }

            return new Point((double)token[0], (double)token[1], (double)token[2]);
        }

        static Beam FindBeam(Model model, string target)
        {
            if (Guid.TryParse(target, out Guid guid))
            {
                ModelObject selected = model.SelectModelObject(new Identifier(guid));
                return selected as Beam;
            }

            var selector = model.GetModelObjectSelector()
                .GetAllObjectsWithType(ModelObject.ModelObjectEnum.BEAM);

            int beamCounter = 1;
            int columnCounter = 1;

            while (selector.MoveNext())
            {
                Beam beam = selector.Current as Beam;
                if (beam == null)
                {
                    continue;
                }

                string storedId = "";
                beam.GetUserProperty(D2AiIdProperty, ref storedId);

                string fallbackId = GetFallbackId(beam, ref beamCounter, ref columnCounter);

                if (string.Equals(storedId, target, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(fallbackId, target, StringComparison.OrdinalIgnoreCase))
                {
                    return beam;
                }
            }

            return null;
        }

        static string GetFallbackId(Beam beam, ref int beamCounter, ref int columnCounter)
        {
            string type = beam.Name == "COLUMN" ? "column" : "beam";

            if (type == "column")
            {
                return $"C{columnCounter++:D3}";
            }

            return $"B{beamCounter++:D3}";
        }

        static void ExportModel(Model model, string projectRoot)
        {
            Console.WriteLine("Exporting model JSON...");

            var selector = model.GetModelObjectSelector()
                .GetAllObjectsWithType(ModelObject.ModelObjectEnum.BEAM);

            List<object> exportedObjects = new List<object>();
            int beamCounter = 1;
            int columnCounter = 1;

            while (selector.MoveNext())
            {
                Beam beam = selector.Current as Beam;
                if (beam == null)
                {
                    continue;
                }

                string storedId = "";
                beam.GetUserProperty(D2AiIdProperty, ref storedId);

                string fallbackId = GetFallbackId(beam, ref beamCounter, ref columnCounter);
                string id = string.IsNullOrWhiteSpace(storedId) ? fallbackId : storedId;

                if (string.IsNullOrWhiteSpace(storedId))
                {
                    beam.SetUserProperty(D2AiIdProperty, id);
                    beam.Modify();
                }

                string type = beam.Name == "COLUMN" ? "column" : "beam";

                exportedObjects.Add(new
                {
                    id,
                    guid = beam.Identifier.GUID.ToString(),
                    type,
                    name = beam.Name,
                    beam_class = beam.Class,
                    coordinates = new
                    {
                        start = new[] { beam.StartPoint.X, beam.StartPoint.Y, beam.StartPoint.Z },
                        end = new[] { beam.EndPoint.X, beam.EndPoint.Y, beam.EndPoint.Z }
                    },
                    profile = beam.Profile.ProfileString,
                    material = beam.Material.MaterialString,
                    length = Math.Round(
                        Math.Sqrt(
                            Math.Pow(beam.EndPoint.X - beam.StartPoint.X, 2) +
                            Math.Pow(beam.EndPoint.Y - beam.StartPoint.Y, 2) +
                            Math.Pow(beam.EndPoint.Z - beam.StartPoint.Z, 2)
                        ),
                        2
                    )
                });
            }

            var finalJson = new
            {
                project = "Tekla Export",
                exported_at = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                total_objects = exportedObjects.Count,
                elements = exportedObjects
            };

            string outputDir = Path.Combine(projectRoot, "output");
            Directory.CreateDirectory(outputDir);

            string outputPath = Path.Combine(outputDir, "model.json");
            File.WriteAllText(outputPath, JsonConvert.SerializeObject(finalJson, Formatting.Indented));

            Console.WriteLine($"Export completed: {outputPath}");
        }
    }
}
