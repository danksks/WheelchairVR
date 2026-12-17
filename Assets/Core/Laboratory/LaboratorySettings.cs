using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WheelchairVR
{
    public sealed class LaboratorySettings
    {
        public string HapticsIssue { get; private set; }
        public string HapticAppId { get; private set; }
        public string HapticApiKey { get; private set; }
        public string HapticDeployment { get; private set; }

        public static LaboratorySettings Load(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return Blocked("LaboratorySettings.json is missing.");

                return Parse(File.ReadAllText(path));
            }
            catch (IOException)
            {
                return Blocked("LaboratorySettings.json could not be read.");
            }
            catch (UnauthorizedAccessException)
            {
                return Blocked("LaboratorySettings.json could not be read.");
            }
        }

        public static LaboratorySettings Parse(string json)
        {
            try
            {
                var root = JObject.Parse(json, new JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
                });
                var haptics = root["bhaptics"] as JObject;
                string appId = ReadString(haptics, "appId");
                string apiKey = ReadString(haptics, "apiKey");
                if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(apiKey))
                    return Blocked("Set local bHaptics App ID and API Key.");

                var deployment = haptics?["deployment"] as JObject;
                var message = deployment?["message"] as JObject;
                var mappings = message?["hapticMappings"] as JArray;
                if (!IsTrue(deployment?["status"]) || ReadString(message, "workspaceId") != appId || mappings == null)
                    return Blocked("Use the published bHaptics deployment for this App ID.");

                var enabled = mappings.OfType<JObject>().Where(entry => IsTrue(entry["enable"]))
                    .Select(entry => ReadString(entry, "key")).ToHashSet(StringComparer.Ordinal);
                string[] missing = HapticFeedbackController.EventIds.Where(id => !enabled.Contains(id)).ToArray();
                if (missing.Length > 0)
                    return Blocked("Deployment is missing enabled events: " + string.Join(", ", missing));

                return new LaboratorySettings
                {
                    HapticAppId = appId,
                    HapticApiKey = apiKey,
                    HapticDeployment = deployment.ToString(Formatting.None)
                };
            }
            catch (JsonException)
            {
                return Blocked("LaboratorySettings.json is invalid.");
            }
        }

        private static LaboratorySettings Blocked(string reason) => new LaboratorySettings
        {
            HapticsIssue = reason
        };

        private static bool IsTrue(JToken token) => token?.Type == JTokenType.Boolean && token.Value<bool>();

        private static string ReadString(JObject obj, string name)
        {
            JToken token = obj?[name];
            return token?.Type == JTokenType.String ? token.Value<string>().Trim() : null;
        }
    }
}
