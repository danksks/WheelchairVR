using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace WheelchairVR
{
    public sealed class LaboratoryStandSettings
    {
        public const string FileName = "LaboratoryStand.json";

        public bool AutoStartBhaptics { get; private set; }

        internal static LaboratoryStandSettings LoadAdjacent()
        {
            string path = Path.Combine(Path.GetDirectoryName(Application.dataPath), FileName);
            try
            {
                return Parse(File.ReadAllText(path));
            }
            catch (IOException)
            {
                return new LaboratoryStandSettings();
            }
            catch (UnauthorizedAccessException)
            {
                return new LaboratoryStandSettings();
            }
        }

        internal static LaboratoryStandSettings Parse(string json)
        {
            try
            {
                var root = JObject.Parse(json, new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
                });
                return new LaboratoryStandSettings
                {
                    AutoStartBhaptics = root["autoStartBhaptics"]?.Type == JTokenType.Boolean &&
                        root.Value<bool>("autoStartBhaptics")
                };
            }
            catch (JsonException)
            {
                return new LaboratoryStandSettings();
            }
        }
    }
}
