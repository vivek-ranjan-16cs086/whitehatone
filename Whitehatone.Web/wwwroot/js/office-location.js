(() => {
    "use strict";
    const form = document.getElementById("office-form");
    const { Latitude: lat, Longitude: lng, RadiusMeters: radius, Name: office } = form.elements;
    const pick = document.getElementById("pick-office");
    const locate = document.getElementById("locate-office");
    const external = document.getElementById("google-office");
    const panel = document.getElementById("office-location");
    const canvas = document.getElementById("office-map");
    const message = document.getElementById("location-message");
    const help = "In Google Maps, right-click the office and click the coordinates to copy them. Paste the pair into either coordinate field.";
    let map, area, point, request = 0;

    function status(text) {
        message.textContent = text;
        panel.hidden = !text && canvas.hidden;
    }

    function position() {
        if (lat.value && lng.value && lat.validity.valid && lng.validity.valid)
            return { lat: lat.valueAsNumber, lng: lng.valueAsNumber };
    }

    function refresh() {
        const center = position();
        const query = center ? center.lat + "," + center.lng : office.value.trim();
        external.href = query ? "https://www.google.com/maps/search/?api=1&query=" + encodeURIComponent(query)
            : "https://www.google.com/maps";
        if (!map) return;
        for (const shape of [point, area]) {
            shape.setVisible(Boolean(center));
            if (center) shape.setCenter(center);
        }
        area.setRadius(radius.validity.valid ? radius.valueAsNumber : 0);
    }

    function select(latitude, longitude) {
        request++;
        lat.value = latitude.toFixed(6);
        lng.value = longitude.toFixed(6);
        refresh();
        if (map) {
            map.panTo(position());
            if (map.getZoom() < 15) map.setZoom(17);
        }
        status("Coordinates updated. Check the location and radius before adding the office.");
    }

    for (const field of [lat, lng]) {
        field.addEventListener("paste", event => {
            const pair = event.clipboardData.getData("text").trim().split(/\s*,\s*/);
            if (pair.length !== 2 || !pair.every(n => /^-?\d+(\.\d+)?$/.test(n))) return;
            event.preventDefault();
            const [y, x] = pair.map(Number);
            if (Math.abs(y) > 90 || Math.abs(x) > 180) return status("Check the latitude and longitude range.");
            select(y, x);
        });
        field.addEventListener("input", () => { request++; refresh(); });
        field.addEventListener("change", () => { if (map && position()) map.panTo(position()); });
    }
    office.addEventListener("input", refresh);
    radius.addEventListener("input", refresh);
    refresh();

    if (navigator.geolocation) {
        locate.hidden = false;
        locate.onclick = () => {
            const token = ++request;
            status("Finding your location…");
            navigator.geolocation.getCurrentPosition(({ coords }) => {
                if (token === request) select(coords.latitude, coords.longitude);
            }, () => {
                if (token === request) status("Location unavailable. " + help);
            }, { enableHighAccuracy: true, timeout: 12000 });
        };
    }

    if (!pick.dataset.key) return status(help);
    pick.hidden = false;
    function failed() {
        canvas.hidden = true;
        pick.hidden = true;
        status("The embedded map is unavailable. " + help);
    }
    pick.onclick = () => {
        if (map) {
            canvas.hidden = !canvas.hidden;
            pick.textContent = canvas.hidden ? "Choose on map" : "Hide map";
            status(canvas.hidden ? "" : "Click the map to set the office location.");
            return;
        }
        pick.disabled = true;
        status("Loading Google Maps…");
        window.gm_authFailure = failed;
        window.initOfficeMap = () => {
            canvas.hidden = false;
            const center = position();
            map = new google.maps.Map(canvas, {
                center: center || { lat: 22.6, lng: 79 },
                zoom: center ? 17 : 5, streetViewControl: false
            });
            const options = { map, clickable: false, visible: false, strokeColor: "#2756a8",
                fillColor: "#2756a8", strokeWeight: 2 };
            area = new google.maps.Circle({ ...options, fillOpacity: 0.15 });
            point = new google.maps.Circle({ ...options, radius: 4, fillOpacity: 1 });
            map.addListener("click", event => {
                if (event.latLng) select(event.latLng.lat(), event.latLng.lng());
            });
            pick.disabled = false;
            pick.textContent = "Hide map";
            status("Click the map to set the office location. The circle shows the attendance radius.");
            refresh();
        };
        const script = document.createElement("script");
        script.async = true;
        script.onerror = failed;
        script.src = "https://maps.googleapis.com/maps/api/js?loading=async&callback=initOfficeMap&key=" +
            encodeURIComponent(pick.dataset.key);
        document.head.append(script);
    };
})();
