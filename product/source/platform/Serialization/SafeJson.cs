using System.Web.Script.Serialization;

namespace Apex.Platform.Serialization
{
    public sealed class SafeJson
    {
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer
        {
            MaxJsonLength = int.MaxValue
        };

        public string Serialize<T>(T value)
        {
            return this.serializer.Serialize(value);
        }

        public T Deserialize<T>(string json)
        {
            if (json != null && json.Contains("\"C"))
            {
                json = System.Text.RegularExpressions.Regex.Replace(
                    json,
                    @"(?<="")[cC]\d{3}_?([a-zA-Z][a-zA-Z0-9_]*)(?=""\s*:)",
                    "$1");
            }
            return this.serializer.Deserialize<T>(json);
        }
    }
}
