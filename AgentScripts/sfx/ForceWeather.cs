// Play-mode only: switches the live weather through the owner (WorldWeatherDirector.TryForceWeather), so
// GameEnvironment.WeatherChanged fires exactly as in a real game. instant=true snaps it; the 24 game-hour hold keeps the
// schedule from rolling a new weather mid-test.
public static class ForceWeather
{
    public static string Storm()
    {
        return Apply("Storm");
    }

    public static string Rain()
    {
        return Apply("Rain");
    }

    public static string Clear()
    {
        return Apply("Clear");
    }

    private static string Apply(string weatherId)
    {
        if (!UnityEngine.Application.isPlaying) return "not in play mode";
        var ok = Zombera.World.CityPipeline.WorldBuilder.WorldWeatherDirector.TryForceWeather(weatherId, true, 24f);
        return "forced=" + ok
               + " weather=" + Zombera.Core.Environment.GameEnvironment.WeatherId
               + " rain01=" + Zombera.Core.Environment.GameEnvironment.Rain01;
    }
}
