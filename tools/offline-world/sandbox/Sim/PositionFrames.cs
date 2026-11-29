using System.IO;
using System.Text.Json;
using Zombera.World.Population;

namespace Zombera.Sandbox.Sim
{
    /// <summary>Captures the same model records and world coordinates as the hourly map.</summary>
    internal static class PositionFrames
    {
        public static void Write(Stream destination, PopulationStore store, string cityId, SimClock clock,
            int dayShift)
        {
            using (var json = new Utf8JsonWriter(destination))
            {
                json.WriteStartObject();
                json.WriteNumber("tick", clock.Tick);
                json.WriteNumber("day", clock.Day + dayShift);
                json.WriteNumber("fraction", clock.DayFraction);
                json.WriteString("city", cityId);
                json.WriteStartArray("people");
                for (var person = 0; person < store.PersonCount; person++)
                {
                    json.WriteStartArray();
                    json.WriteNumberValue(store.PersonId[person]);
                    json.WriteNumberValue(store.X[person]);
                    json.WriteNumberValue(store.Z[person]);
                    json.WriteNumberValue(store.State[person]);
                    json.WriteEndArray();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            destination.WriteByte((byte)'\n');
        }
    }
}
