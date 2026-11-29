#if GAME_GE_1_22
using System;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ExpandedLib.Recording;

/// <summary>The game time, its speed and the weather at a position, and what changed in them between two
/// reads.</summary>
internal sealed class RecorderWorld
{
  private const double JumpSlackHours = 0.05;

  private double hours;
  private double rate;
  private JToken weather;

  /// <summary>Takes the state at <paramref name="at"/> as the one the next <see cref="Read"/> compares
  /// with.</summary>
  public RecorderWorld(ICoreAPI api, BlockPos at)
  {
    IGameCalendar calendar = api.World.Calendar;
    hours = calendar.TotalHours;
    rate = Rate(calendar);
    weather = Weather(api, at);
  }

  /// <summary>The state at <paramref name="at"/>.</summary>
  /// <returns><c>totalHours</c>, <c>speed</c>, <c>speedMul</c>, <c>weather</c> (<c>pattern</c>, <c>event</c> and
  /// <c>wind</c> codes of the map region, <c>precipitation</c> when overridden; empty with no simulation for the
  /// region, <c>{"error": message}</c> when reading threw) and <c>windSpeed</c>, absent when the game gives
  /// none.</returns>
  public static JObject State(ICoreAPI api, BlockPos at)
  {
    IGameCalendar calendar = api.World.Calendar;
    var state = new JObject
    {
      ["totalHours"] = Math.Round(calendar.TotalHours, 3),
      ["speed"] = Math.Round(calendar.SpeedOfTime, 3),
      ["speedMul"] = Math.Round(calendar.CalendarSpeedMul, 3),
      ["weather"] = Weather(api, at),
    };
    if (api.World.BlockAccessor.GetWindSpeedAt(at) is { } wind)
      state["windSpeed"] = Math.Round(wind.Length(), 3);
    return state;
  }

  /// <summary>Compares the world at <paramref name="at"/> with the last read.</summary>
  /// <param name="dtSeconds">The real time since the last read, in seconds.</param>
  /// <returns>Null when nothing changed; else <see cref="State"/> with <c>changed</c>, listing <c>time</c> for a
  /// calendar that went back or ran past what its speed gives in <paramref name="dtSeconds"/> (then with
  /// <c>skippedHours</c>, game hours), <c>speed</c> for a speed more than 1% from the last one reported, and
  /// <c>weather</c> for another pattern, event, wind or precipitation override.</returns>
  public JObject? Read(ICoreAPI api, BlockPos at, float dtSeconds)
  {
    IGameCalendar calendar = api.World.Calendar;
    var changed = new JArray();
    double now = calendar.TotalHours;
    double nowRate = Rate(calendar);
    double advance = now - hours;
    double expected = dtSeconds * Math.Max(rate, nowRate) / 3600.0;
    double skipped = 0;
    if (advance < -JumpSlackHours || advance > expected * 1.5 + JumpSlackHours)
    {
      changed.Add("time");
      skipped = advance - expected;
    }
    hours = now;
    if (Math.Abs(nowRate - rate) > Math.Abs(rate) * 0.01)
    {
      changed.Add("speed");
      rate = nowRate;
    }
    JToken nowWeather = Weather(api, at);
    if (!JToken.DeepEquals(nowWeather, weather))
    {
      changed.Add("weather");
      weather = nowWeather;
    }
    if (changed.Count == 0)
      return null;
    JObject state = State(api, at);
    state["changed"] = changed;
    if (skipped != 0)
      state["skippedHours"] = Math.Round(skipped, 3);
    return state;
  }

  // Game seconds per real second.
  private static double Rate(IGameCalendar calendar) =>
    calendar.SpeedOfTime * calendar.CalendarSpeedMul;

  private static JToken Weather(ICoreAPI api, BlockPos at)
  {
    try
    {
      var result = new JObject();
      if (api.ModLoader.GetModSystem<WeatherSystemBase>() is not { } system)
        return result;
      int size = api.World.BlockAccessor.RegionSize;
      if (
        size > 0
        && system.weatherSimByMapRegion.TryGetValue(
          system.MapRegionIndex2D(at.X / size, at.Z / size),
          out WeatherSimulationRegion? region
        )
      )
      {
        result["pattern"] = region.NewWePattern?.config?.Code;
        result["event"] = region.CurWeatherEvent?.config?.Code;
        result["wind"] = region.CurWindPattern?.config?.Code;
      }
      if (system.OverridePrecipitation is { } precipitation)
        result["precipitation"] = Math.Round(precipitation, 3);
      return result;
    }
    catch (Exception e)
    {
      return new JObject { ["error"] = e.Message };
    }
  }
}
#endif
