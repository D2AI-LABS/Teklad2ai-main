using System;
using System.IO;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Tekla.Structures;
using Tekla.Structures.Model;
using Tekla.Structures.Geometry3d;

namespace tekla_plugin
{
    class Program
    {
        static void Main(string[] args)
        {
            Console.WriteLine("=================================");
            Console.WriteLine("TeklaD2AI Started");
            Console.WriteLine("=================================");

            Model model = new Model();

            if (!model.GetConnectionStatus())
            {
                Console.WriteLine("ERROR: Tekla not connected.");
                return;
            }

            Console.WriteLine("Tekla connected successfully.");

            string inputPath =
                @"F:\TeklaD2ai\output_json\beam.json";

            if (!File.Exists(inputPath))
            {
                Console.WriteLine("ERROR: beam.json not found.");
                return;
            }

            Console.WriteLine("Reading JSON...");

            string json = File.ReadAllText(inputPath);

            JObject root = JObject.Parse(json);

            string action =
                root["action"]?.ToString()
                ?? "create";

            Console.WriteLine("---------------------------------");
            Console.WriteLine($"ACTION : {action}");
            Console.WriteLine("---------------------------------");

            JArray elements =
                (JArray)root["elements"];

            if (elements == null)
            {
                Console.WriteLine("ERROR: elements array not found.");
                return;
            }

            int createdCount = 0;

            foreach (var item in elements)
            {
                try
                {
                    // DELETE MODE
                    if (action.ToLower() == "delete")
                    {
                        DeleteObject(model, item);
                        continue;
                    }

                    // CREATE MODE

                    string id =
                        item["id"]?.ToString() ?? "";

                    string type =
                        item["type"]?.ToString() ?? "beam";

                    double startX =
                        (double)item["coordinates"]["start"][0];

                    double startY =
                        (double)item["coordinates"]["start"][1];

                    double startZ =
                        (double)item["coordinates"]["start"][2];

                    double endX =
                        (double)item["coordinates"]["end"][0];

                    double endY =
                        (double)item["coordinates"]["end"][1];

                    double endZ =
                        (double)item["coordinates"]["end"][2];

                    string profile =
                        item["profile"]?.ToString()
                        ?? "D100";

                    string material =
                        item["material"]?.ToString()
                        ?? "Steel_Undefined";

                    Beam beam = new Beam();

                    beam.StartPoint =
                        new Point(startX, startY, startZ);

                    beam.EndPoint =
                        new Point(endX, endY, endZ);

                    beam.Profile.ProfileString =
                        profile;

                    beam.Material.MaterialString =
                        material;

                    if (type.ToLower() == "column")
                    {
                        beam.Name = "COLUMN";
                        beam.Class = "2";
                    }
                    else
                    {
                        beam.Name = "BEAM";
                        beam.Class = "3";
                    }

                    bool inserted = beam.Insert();

                    Console.WriteLine(
                        $"[{id}] {type} -> Insert = {inserted}"
                    );

                    if (inserted)
                        createdCount++;
                }
                catch (Exception ex)
                {
                    Console.WriteLine(
                        $"ERROR: {ex.Message}"
                    );
                }
            }

            model.CommitChanges();

            Console.WriteLine("---------------------------------");
            Console.WriteLine($"TOTAL CREATED : {createdCount}");
            Console.WriteLine("---------------------------------");

            ExportModel(model);

            Console.WriteLine("Process Completed.");
        }

        static void DeleteObject(
            Model model,
            JToken item)
        {
            try
            {
                string guid =
                    item["guid"]?.ToString();

                if (string.IsNullOrEmpty(guid))
                {
                    Console.WriteLine(
                        "GUID missing."
                    );
                    return;
                }

                Identifier identifier =
                    new Identifier(
                        new Guid(guid)
                    );

                ModelObject obj =
                    model.SelectModelObject(
                        identifier
                    );

                if (obj == null)
                {
                    Console.WriteLine(
                        $"Object not found: {guid}"
                    );
                    return;
                }

                bool deleted =
                    obj.Delete();

                Console.WriteLine(
                    $"DELETE {guid} = {deleted}"
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"DELETE ERROR: {ex.Message}"
                );
            }
        }

        static void ExportModel(Model model)
        {
            Console.WriteLine("Exporting model JSON...");

            var selector =
                model.GetModelObjectSelector()
                .GetAllObjectsWithType(
                    ModelObject.ModelObjectEnum.BEAM
                );

            List<object> exportedObjects =
                new List<object>();

            int beamCounter = 1;
            int columnCounter = 1;

            while (selector.MoveNext())
            {
                Beam beam =
                    selector.Current as Beam;

                if (beam == null)
                    continue;

                string type =
                    beam.Name == "COLUMN"
                    ? "column"
                    : "beam";

                string generatedId;

                if (type == "column")
                {
                    generatedId =
                        $"C{columnCounter:D3}";
                    columnCounter++;
                }
                else
                {
                    generatedId =
                        $"B{beamCounter:D3}";
                    beamCounter++;
                }

                exportedObjects.Add(
                    new
                    {
                        id = generatedId,

                        guid =
                            beam.Identifier.GUID.ToString(),

                        type = type,

                        name = beam.Name,

                        beam_class = beam.Class,

                        coordinates = new
                        {
                            start = new double[]
                            {
                                beam.StartPoint.X,
                                beam.StartPoint.Y,
                                beam.StartPoint.Z
                            },

                            end = new double[]
                            {
                                beam.EndPoint.X,
                                beam.EndPoint.Y,
                                beam.EndPoint.Z
                            }
                        },

                        profile =
                            beam.Profile.ProfileString,

                        material =
                            beam.Material.MaterialString,

                        length =
                            Math.Round(
                                Math.Sqrt(
                                    Math.Pow(
                                        beam.EndPoint.X - beam.StartPoint.X, 2)
                                    +
                                    Math.Pow(
                                        beam.EndPoint.Y - beam.StartPoint.Y, 2)
                                    +
                                    Math.Pow(
                                        beam.EndPoint.Z - beam.StartPoint.Z, 2)
                                ),
                                2
                            )
                    }
                );
            }

            var finalJson =
                new
                {
                    project = "Tekla Export",

                    exported_at =
                        DateTime.Now.ToString(
                            "yyyy-MM-dd HH:mm:ss"
                        ),

                    total_objects =
                        exportedObjects.Count,

                    elements =
                        exportedObjects
                };

            string output =
                JsonConvert.SerializeObject(
                    finalJson,
                    Formatting.Indented
                );

            string outputPath =
                @"F:\TeklaD2ai\output\model.json";

            File.WriteAllText(
                outputPath,
                output
            );

            Console.WriteLine(
                $"Export completed: {outputPath}"
            );
        }
    }
}