using System.Globalization;
using System.Text.Json;
using AplikacjaMobilna.Models;
using AplikacjaMobilna.PageModels;

namespace AplikacjaMobilna.Pages;

public partial class WalkPage : ContentPage
{
    private readonly WalkPageViewModel _viewModel;
    private bool _isMapLoaded = false;

    public WalkPage()
    {
        InitializeComponent();
        _viewModel = new WalkPageViewModel();
        BindingContext = _viewModel;

        _viewModel.LocationUpdated += OnLocationUpdated;
        _viewModel.WalkReset += OnWalkReset;
        _viewModel.RouteHistoryRequested += OnRouteHistoryRequested;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        if (!_isMapLoaded)
        {
            _isMapLoaded = true;
            await InitializeMapAsync();
        }

        await _viewModel.LoadCalendarAsync();
    }

    private async Task InitializeMapAsync()
    {
        double startLat = 52.2297;
        double startLon = 21.0122;

        try
        {
            var status = await Permissions.RequestAsync<Permissions.LocationWhenInUse>();
            if (status == PermissionStatus.Granted)
            {
                var loc = await Geolocation.Default.GetLastKnownLocationAsync()
                          ?? await Geolocation.Default.GetLocationAsync(new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(5)));

                if (loc != null)
                {
                    startLat = loc.Latitude;
                    startLon = loc.Longitude;
                }
            }
        }
        catch { }

        var existingCoords = _viewModel.RoutePoints
            .Select(p => new[] { p.Latitude, p.Longitude })
            .ToList();
        string coordsJson = JsonSerializer.Serialize(existingCoords);

        WalkMapWebView.Source = new HtmlWebViewSource
        {
            Html = GenerateWalkMapHtml(startLat, startLon, coordsJson)
        };
    }

    private void OnLocationUpdated(double lat, double lon, bool addToRoute)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                string latStr = lat.ToString(CultureInfo.InvariantCulture);
                string lonStr = lon.ToString(CultureInfo.InvariantCulture);
                string addJs = addToRoute ? "true" : "false";

                await WalkMapWebView.EvaluateJavaScriptAsync($"updatePosition({latStr}, {lonStr}, {addJs});");
            }
            catch { }
        });
    }

    private void OnWalkReset()
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                await WalkMapWebView.EvaluateJavaScriptAsync("resetRoute();");
            }
            catch { }
        });
    }

    private void OnRouteHistoryRequested(List<WalkRoutePoint> points, string title)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                var coords = points.Select(p => new[] { p.Lat, p.Lon }).ToList();
                string json = JsonSerializer.Serialize(coords);
                string safeTitle = JsonSerializer.Serialize(title);
                await WalkMapWebView.EvaluateJavaScriptAsync($"showHistoricalRoute({json}, {safeTitle});");
            }
            catch { }
        });
    }

    private static string GenerateWalkMapHtml(double lat, double lon, string initialCoordsJson)
    {
        string latStr = lat.ToString(CultureInfo.InvariantCulture);
        string lonStr = lon.ToString(CultureInfo.InvariantCulture);

        return $@"
<!DOCTYPE html>
<html>
<head>
    <meta name='viewport' content='width=device-width, initial-scale=1.0, maximum-scale=1.0, user-scalable=no' />
    <link rel='stylesheet' href='https://unpkg.com/leaflet@1.9.4/dist/leaflet.css' />
    <script src='https://unpkg.com/leaflet@1.9.4/dist/leaflet.js'></script>
    <style>
        body, html, #map {{ margin: 0; padding: 0; height: 100%; width: 100%; }}
    </style>
</head>
<body>
    <div id='map'></div>
    <script>
        var initialPoints = {initialCoordsJson};
        var startCenter = initialPoints.length > 0 ? initialPoints[initialPoints.length - 1] : [{latStr}, {lonStr}];

        var map = L.map('map').setView(startCenter, 16);

        L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Street_Map/MapServer/tile/{{z}}/{{y}}/{{x}}', {{
            maxZoom: 19,
            attribution: 'Tiles © Esri'
        }}).addTo(map);

        var routeLine = L.polyline(initialPoints, {{
            color: '#0F766E',
            weight: 6,
            opacity: 0.85
        }}).addTo(map);

        var currentMarker = L.circleMarker(startCenter, {{
            color: '#FFFFFF',
            weight: 3,
            fillColor: '#2563EB',
            fillOpacity: 1,
            radius: 9
        }}).addTo(map).bindPopup('Twoja obecna pozycja');

        var startMarker = null;
        var endMarker = null;

        if (initialPoints.length > 0) {{
            startMarker = L.circleMarker(initialPoints[0], {{
                color: '#166534',
                fillColor: '#22C55E',
                fillOpacity: 0.9,
                radius: 7
            }}).addTo(map).bindPopup('Start spaceru');
        }}

        function updatePosition(lat, lon, addToRoute) {{
            var pos = [lat, lon];
            currentMarker.setLatLng(pos);
            map.panTo(pos);

            if (addToRoute) {{
                if (!startMarker && routeLine.getLatLngs().length === 0) {{
                    startMarker = L.circleMarker(pos, {{
                        color: '#166534',
                        fillColor: '#22C55E',
                        fillOpacity: 0.9,
                        radius: 7
                    }}).addTo(map).bindPopup('Start spaceru');
                }}
                routeLine.addLatLng(pos);
            }}
        }}

        function resetRoute() {{
            routeLine.setLatLngs([]);
            if (startMarker) {{
                map.removeLayer(startMarker);
                startMarker = null;
            }}
            if (endMarker) {{
                map.removeLayer(endMarker);
                endMarker = null;
            }}
        }}

        function showHistoricalRoute(points, label) {{
            resetRoute();
            if (!points || points.length === 0) return;

            routeLine.setLatLngs(points);

            startMarker = L.circleMarker(points[0], {{
                color: '#166534',
                fillColor: '#22C55E',
                fillOpacity: 0.95,
                radius: 8
            }}).addTo(map).bindPopup('Start: ' + label);

            var lastPt = points[points.length - 1];
            endMarker = L.circleMarker(lastPt, {{
                color: '#991B1B',
                fillColor: '#EF4444',
                fillOpacity: 0.95,
                radius: 8
            }}).addTo(map).bindPopup('Koniec: ' + label);

            var bounds = L.latLngBounds(points);
            map.fitBounds(bounds, {{ padding: [30, 30] }});
        }}
    </script>
</body>
</html>";
    }
}