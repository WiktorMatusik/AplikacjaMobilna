using System.Globalization;
using System.Text.Json;
using AplikacjaMobilna.Models;
using AplikacjaMobilna.PageModels;

namespace AplikacjaMobilna.Pages;

public partial class CaregiverPage : ContentPage
{
    private readonly CaregiverPageViewModel _viewModel;
    private bool _mapReady;

    public CaregiverPage()
    {
        InitializeComponent();
        _viewModel = new CaregiverPageViewModel();
        BindingContext = _viewModel;
        _viewModel.SeniorLocationLoaded += OnSeniorLocationLoaded;
        _viewModel.SeniorWalkRouteRequested += OnSeniorWalkRouteRequested;
        InitMap();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
#if ANDROID
        var notificationPermission = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
        if (notificationPermission != PermissionStatus.Granted)
            notificationPermission = await Permissions.RequestAsync<Permissions.PostNotifications>();

        _viewModel.CanShowFallNotifications = notificationPermission == PermissionStatus.Granted;
#endif
        await _viewModel.LoadSeniorsAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
    }

    private void InitMap()
    {
        string html = """
<!DOCTYPE html>
<html>
<head>
<meta name="viewport" content="width=device-width, initial-scale=1.0, maximum-scale=1.0, user-scalable=no" />
<link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css" />
<script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js"></script>
<style>
  html, body, #map { height: 100%; margin: 0; padding: 0; }
</style>
</head>
<body>
<div id="map"></div>
<script>
  var map = L.map('map').setView([52.2297, 21.0122], 15);
  L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Street_Map/MapServer/tile/{z}/{y}/{x}', {
      maxZoom: 19
  }).addTo(map);
  var marker = null;
  var routeLine = L.polyline([], { color: '#0F766E', weight: 5, opacity: 0.9 }).addTo(map);
  var startMarker = null;
  var endMarker = null;

  function setSeniorMarker(lat, lon, label) {
      map.setView([lat, lon], 16);
      if (marker) {
          marker.setLatLng([lat, lon]).bindPopup(label).openPopup();
      } else {
          marker = L.marker([lat, lon]).addTo(map).bindPopup(label).openPopup();
      }
  }

  function showSeniorRoute(points, label) {
      routeLine.setLatLngs([]);
      if (startMarker) { map.removeLayer(startMarker); startMarker = null; }
      if (endMarker) { map.removeLayer(endMarker); endMarker = null; }

      if (!points || points.length === 0) return;

      routeLine.setLatLngs(points);
      startMarker = L.circleMarker(points[0], {
          color: '#166534', fillColor: '#22C55E', fillOpacity: 0.95, radius: 7
      }).addTo(map).bindPopup('Start: ' + label);

      var lastPt = points[points.length - 1];
      endMarker = L.circleMarker(lastPt, {
          color: '#991B1B', fillColor: '#EF4444', fillOpacity: 0.95, radius: 7
      }).addTo(map).bindPopup('Koniec: ' + label);

      map.fitBounds(L.latLngBounds(points), { padding: [25, 25] });
  }
</script>
</body>
</html>
""";
        SeniorMapWebView.Navigated += (_, _) =>
        {
            _mapReady = true;
            if (_viewModel.HasSeniorLocation && _viewModel.SelectedSenior != null)
            {
                UpdateMarker(_viewModel.CurrentSeniorLatitude, _viewModel.CurrentSeniorLongitude, _viewModel.SelectedSenior.DisplayName);
            }
        };
        SeniorMapWebView.Source = new HtmlWebViewSource { Html = html };
    }

    private void OnSeniorLocationLoaded(object? sender, (double Lat, double Lon, string Label) data)
    {
        MainThread.BeginInvokeOnMainThread(() => UpdateMarker(data.Lat, data.Lon, data.Label));
    }

    private void OnSeniorWalkRouteRequested(List<WalkRoutePoint> points, string label)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (!_mapReady)
                return;

            var coords = points.Select(p => new[] { p.Lat, p.Lon }).ToList();
            string json = JsonSerializer.Serialize(coords);
            string safeLabel = JsonSerializer.Serialize(label);
            await SeniorMapWebView.EvaluateJavaScriptAsync($"showSeniorRoute({json}, {safeLabel});");
        });
    }

    private void UpdateMarker(double lat, double lon, string label)
    {
        if (!_mapReady)
            return;

        string safeLabel = label.Replace("'", "\\'");
        string js = string.Format(
            CultureInfo.InvariantCulture,
            "setSeniorMarker({0}, {1}, '{2}');",
            lat, lon, safeLabel);

        _ = SeniorMapWebView.EvaluateJavaScriptAsync(js);
    }
}