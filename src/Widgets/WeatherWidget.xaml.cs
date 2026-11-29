using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TaskDock.Services;

namespace TaskDock.Widgets;

/// <summary>Aktuelles Wetter und Vorhersage über Open-Meteo (kostenlos, ohne Konto/Schlüssel).</summary>
public partial class WeatherWidget : UserControl
{
    public sealed record HourItem(string Label, string Icon, string Temp);
    public sealed record DayItem(string Day, string Icon, string Rain, string Min, string Max, Thickness BarMargin, double BarWidth);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(15) };
    private Settings? _settings;
    private DateTime _closedAt;
    private DateTime _updated;

    public WeatherWidget()
    {
        InitializeComponent();
        _timer.Tick += async (_, _) => await RefreshAsync();
        Flyout.Closed += (_, _) => _closedAt = DateTime.Now;
    }

    private readonly DispatcherTimer _retryTimer = new();
    private TimeSpan _retryDelay = TimeSpan.FromSeconds(30);
    private bool _hasData;

    private static string CachePath => Path.Combine(AppPaths.DataDir, "weather-cache.json");
    private sealed record Cache(double Lat, double Lon, DateTime Time, string Json);

    public void Init(Settings settings)
    {
        _settings = settings;
        _retryTimer.Tick += async (_, _) =>
        {
            _retryTimer.Stop();
            await RefreshAsync();
        };
        // Ort sofort zeigen und die letzte Vorhersage aus dem Zwischenspeicher – auch ohne Netz beim Start
        if (_settings.WeatherLat != null)
        {
            CityText.Text = _settings.WeatherCity ?? "";
            TempText.Text = "–";
            LoadCache();
        }
        _ = RefreshAsync();
        _timer.Start();
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(CachePath) || _settings?.WeatherLat is not double lat || _settings.WeatherLon is not double lon) return;
            var cache = JsonSerializer.Deserialize<Cache>(File.ReadAllText(CachePath));
            if (cache == null || Math.Abs(cache.Lat - lat) > 0.001 || Math.Abs(cache.Lon - lon) > 0.001) return;
            if (DateTime.Now - cache.Time > TimeSpan.FromHours(6)) return;
            Render(cache.Json, cache.Time);
        }
        catch (Exception ex) { Log.Error("Wetter-Zwischenspeicher", ex); }
    }

    private async void OnClick(object sender, RoutedEventArgs e)
    {
        if ((DateTime.Now - _closedAt).TotalMilliseconds < 250) return;
        if (_settings?.WeatherLat == null)
        {
            await AskCityAsync();
            return;
        }
        Flyout.IsOpen = !Flyout.IsOpen;
        if (Flyout.IsOpen && DateTime.Now - _updated > TimeSpan.FromMinutes(10)) await RefreshAsync();
    }

    private async void ChangeCity_Click(object sender, RoutedEventArgs e)
    {
        Flyout.IsOpen = false;
        await AskCityAsync();
    }

    public async Task AskCityAsync()
    {
        if (_settings == null) return;
        var city = InputDialog.Ask("Wetter", "Für welchen Ort soll das Wetter angezeigt werden?", _settings.WeatherCity);
        if (string.IsNullOrWhiteSpace(city)) return;

        try
        {
            var url = "https://geocoding-api.open-meteo.com/v1/search?count=1&language=de&format=json&name="
                      + Uri.EscapeDataString(city.Trim());
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0)
            {
                CityText.Text = "Ort nicht gefunden";
                return;
            }
            var r = results[0];
            _settings.WeatherCity = r.GetProperty("name").GetString();
            _settings.WeatherLat = r.GetProperty("latitude").GetDouble();
            _settings.WeatherLon = r.GetProperty("longitude").GetDouble();
            _settings.Save();
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Ort suchen", ex);
            CityText.Text = "keine Verbindung";
        }
    }

    internal string DebugText => $"{TempText.Text} {CityText.Text} | Stunden={HourList.Items.Count} | Tage={DayList.Items.Count}";

    /// <summary>Testmodus: Vorhersage-Fenster mit echten Daten zurückgeben (ohne es zu öffnen).</summary>
    internal async Task<FrameworkElement?> PrepareSnapshotAsync()
    {
        if (_settings?.WeatherLat == null) return null;
        if (HourList.Items.Count == 0) await RefreshAsync();
        return Flyout.Child as FrameworkElement;
    }

    private async Task RefreshAsync()
    {
        if (_settings?.WeatherLat is not double lat || _settings.WeatherLon is not double lon)
        {
            Icon.Text = "⛅";
            TempText.Text = "Wetter";
            CityText.Text = "Ort festlegen";
            ToolTip = "Klicken, um einen Ort festzulegen";
            return;
        }

        try
        {
            var url = "https://api.open-meteo.com/v1/forecast?latitude=" + lat.ToString("0.###", CultureInfo.InvariantCulture)
                + "&longitude=" + lon.ToString("0.###", CultureInfo.InvariantCulture)
                + "&current=temperature_2m,apparent_temperature,weather_code,is_day,wind_speed_10m,relative_humidity_2m"
                + "&hourly=temperature_2m,weather_code,is_day"
                + "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max"
                + "&forecast_days=7&timezone=auto";
            var json = await Http.GetStringAsync(url);
            Render(json, DateTime.Now);
            _retryDelay = TimeSpan.FromSeconds(30);
            try { File.WriteAllText(CachePath, JsonSerializer.Serialize(new Cache(lat, lon, DateTime.Now, json))); }
            catch { }
        }
        catch (Exception ex)
        {
            Log.Write($"Wetter nicht erreichbar ({ex.Message.Trim()}) – neuer Versuch in {_retryDelay.TotalSeconds:0} s");
            // Ort bleibt sichtbar; ohne Netz (z. B. direkt nach dem Hochfahren) bald erneut versuchen
            CityText.Text = _hasData ? _settings.WeatherCity ?? "" : $"{_settings.WeatherCity} · offline";
            _retryTimer.Interval = _retryDelay;
            _retryTimer.Start();
            _retryDelay = TimeSpan.FromSeconds(Math.Min(900, _retryDelay.TotalSeconds * 2));
        }
    }

    /// <summary>Zeigt eine Open-Meteo-Antwort an (frisch oder aus dem Zwischenspeicher).</summary>
    private void Render(string json, DateTime time)
    {
        if (_settings == null) return;
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var culture = CultureInfo.CurrentCulture;

            // Jetzt
            var current = root.GetProperty("current");
            double temp = current.GetProperty("temperature_2m").GetDouble();
            double feels = current.GetProperty("apparent_temperature").GetDouble();
            int code = current.GetProperty("weather_code").GetInt32();
            bool day = current.GetProperty("is_day").GetInt32() == 1;
            double wind = current.GetProperty("wind_speed_10m").GetDouble();
            double humidity = current.GetProperty("relative_humidity_2m").GetDouble();
            var (icon, text) = Describe(code, day);

            Icon.Text = icon;
            TempText.Text = Deg(temp);
            CityText.Text = _settings.WeatherCity ?? "";
            NowIcon.Text = icon;
            NowTemp.Text = Deg(temp);
            NowText.Text = $"{text} · gefühlt {Deg(feels)}";
            NowCity.Text = _settings.WeatherCity ?? "";
            NowDetails.Text = $"Wind {wind:0} km/h\nLuftfeuchte {humidity:0} %";
            ToolTip = $"{_settings.WeatherCity}: {text}, {temp:0.#} °C\nKlicken: Vorhersage";

            // Nächste 12 Stunden
            var hourly = root.GetProperty("hourly");
            var times = hourly.GetProperty("time");
            var temps = hourly.GetProperty("temperature_2m");
            var codes = hourly.GetProperty("weather_code");
            var days = hourly.GetProperty("is_day");
            var hours = new List<HourItem>();
            var now = DateTime.Now;
            for (int i = 0; i < times.GetArrayLength() && hours.Count < 8; i++)
            {
                var t = DateTime.Parse(times[i].GetString()!, CultureInfo.InvariantCulture);
                if (t < now.AddMinutes(-30)) continue;
                var (hIcon, _) = Describe(codes[i].GetInt32(), days[i].GetInt32() == 1);
                string label = hours.Count == 0 ? "Jetzt" : t.ToString(culture.DateTimeFormat.ShortTimePattern.Contains('H') ? "HH" : "h tt", culture).Trim();
                hours.Add(new HourItem(label, hIcon, Deg(temps[i].GetDouble())));
            }
            HourList.ItemsSource = hours;

            // Nächste 7 Tage
            var daily = root.GetProperty("daily");
            var dTimes = daily.GetProperty("time");
            var dCodes = daily.GetProperty("weather_code");
            var dMax = daily.GetProperty("temperature_2m_max");
            var dMin = daily.GetProperty("temperature_2m_min");
            var dRain = daily.GetProperty("precipitation_probability_max");
            int n = dTimes.GetArrayLength();
            double lowest = double.MaxValue, highest = double.MinValue;
            for (int i = 0; i < n; i++)
            {
                lowest = Math.Min(lowest, dMin[i].GetDouble());
                highest = Math.Max(highest, dMax[i].GetDouble());
            }
            double span = Math.Max(1, highest - lowest);
            const double barWidth = 150;
            var list = new List<DayItem>();
            for (int i = 0; i < n; i++)
            {
                var date = DateTime.Parse(dTimes[i].GetString()!, CultureInfo.InvariantCulture);
                string name = i == 0 ? "Heute" : i == 1 ? "Morgen" : date.ToString("ddd", German).TrimEnd('.');
                var (dIcon, _) = Describe(dCodes[i].GetInt32(), true);
                double min = dMin[i].GetDouble(), max = dMax[i].GetDouble();
                int rain = dRain[i].ValueKind == JsonValueKind.Number ? dRain[i].GetInt32() : 0;
                double left = (min - lowest) / span * barWidth;
                double width = Math.Max(6, (max - min) / span * barWidth);
                list.Add(new DayItem(name, dIcon, rain >= 20 ? $"💧{rain}%" : "", Deg(min), Deg(max), new Thickness(left, 0, 0, 0), width));
            }
            DayList.ItemsSource = list;

            _updated = time;
            _hasData = true;
            UpdatedText.Text = $"Stand {_updated.ToString("t", culture)} · Daten: Open-Meteo";
        }
    }

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static string Deg(double t) => $"{Math.Round(t) + 0.0:0}°"; // + 0.0 macht aus "-0" eine "0"

    private static (string Icon, string Text) Describe(int code, bool day) => code switch
    {
        0 => (day ? "☀" : "🌙", "Klar"),
        1 => (day ? "🌤" : "🌙", "Überwiegend klar"),
        2 => ("⛅", "Teilweise bewölkt"),
        3 => ("☁", "Bedeckt"),
        45 or 48 => ("☁", "Nebel"),
        >= 51 and <= 57 => ("🌦", "Nieselregen"),
        >= 61 and <= 67 => ("🌧", "Regen"),
        >= 71 and <= 77 => ("🌨", "Schnee"),
        >= 80 and <= 82 => ("🌦", "Regenschauer"),
        85 or 86 => ("🌨", "Schneeschauer"),
        >= 95 => ("⛈", "Gewitter"),
        _ => ("☁", "Bewölkt"),
    };
}
