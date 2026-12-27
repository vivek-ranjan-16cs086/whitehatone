(() => {
    "use strict";
    const form = document.getElementById("office-form");
    const { Latitude: lat, Longitude: lng, RadiusMeters: radius } = form.elements;
    const address = ["Name", "Address", "City", "State", "PostalCode"].map(name => form.elements.namedItem(name));
    const pick = document.getElementById("pick-office");
    const locate = document.getElementById("locate-office");
    const external = document.getElementById("google-office");
    const link = document.getElementById("office-link");
    const panel = document.getElementById("office-location");
    const canvas = document.getElementById("office-map");
    const message = document.getElementById("location-message");
    let map, area, point, request = 0;

    function status(text) {
        message.textContent = text;
        panel.hidden = !text && canvas.hidden;
    }

    function position() {
        if (lat.value && lng.value) return { lat: Number(lat.value), lng: Number(lng.value) };
    }

    function refresh() {
        const center = position();
        const query = center ? center.lat + "," + center.lng : address.map(field => field.value.trim()).filter(Boolean).join(", ");
        external.href = query ? "https://www.google.com/maps/search/?api=1&query=" + encodeURIComponent(query)
            : "https://www.google.com/maps";
        if (!map) return;
        for (const shape of [point, area]) {
            shape.setVisible(Boolean(center));
            if (center) shape.setCenter(center);
        }
        area.setRadius(radius.validity.valid ? radius.valueAsNumber : 0);
    }

    function select(latitude, longitude, note = "") {
        request++;
        lat.value = latitude.toFixed(6);
        lng.value = longitude.toFixed(6);
        refresh();
        if (map) {
            map.panTo(position());
            if (map.getZoom() < 15) map.setZoom(17);
        }
        status("Location set. " + note);
    }

    // The marked place (!3d…!4d…) comes before the centre of the visible map (@…).
    function coordinates(text) {
        const number = "(-?\\d{1,3}(?:\\.\\d+)?)";
        let decoded = text.trim();
        try { decoded = decodeURIComponent(decoded); } catch { /* Not a link: read it as it is. */ }
        for (const pattern of ["!3d" + number + "!4d" + number, "[?&](?:q|query|ll|destination)=" + number + ",[\\s+]*" + number,
            "@" + number + "," + number, "^" + number + "\\s*,\\s*" + number + "$"]) {
            const pair = decoded.match(new RegExp(pattern))?.slice(1).map(Number);
            if (pair && Math.abs(pair[0]) <= 90 && Math.abs(pair[1]) <= 180) return pair;
        }
    }

    for (const field of [...address, radius]) field.addEventListener("input", refresh);
    refresh();

    // Read-only fields are skipped by the browser's own required check.
    form.addEventListener("submit", event => {
        if (position()) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        status("Set the location of the company before saving.");
        panel.scrollIntoView({ block: "center" });
    }, true);

    link.querySelector("input").addEventListener("input", event => {
        const text = event.target.value;
        if (!text.trim()) return status("");
        const pair = coordinates(text);
        if (pair) select(...pair);
        else status("This link does not contain a location. Open the company in Google Maps and copy the full link from the address bar, not the short Share link.");
    });

    if (navigator.geolocation) {
        locate.hidden = false;
        locate.onclick = () => {
            const token = ++request;
            status("Finding your location…");
            navigator.geolocation.getCurrentPosition(({ coords }) => {
                if (token !== request) return;
                link.querySelector("input").value = "";
                select(coords.latitude, coords.longitude, "Accurate to about " + Math.round(coords.accuracy) + " metres.");
            }, () => {
                if (token === request) status("Your location is unavailable. Allow location access in the browser, or use Google Maps.");
            }, { enableHighAccuracy: true, timeout: 12000 });
        };
    }

    // Without the embedded map, a pasted Google Maps link fills in the location.
    if (!pick.dataset.key) { link.hidden = false; return; }
    pick.hidden = false;
    function failed() {
        canvas.hidden = true;
        pick.hidden = true;
        link.hidden = false;
        status("The embedded map is unavailable. Open Google Maps and paste the link of the company.");
    }
    pick.onclick = () => {
        if (map) {
            canvas.hidden = !canvas.hidden;
            pick.textContent = canvas.hidden ? "Choose on Google Maps" : "Hide map";
            status(canvas.hidden ? "" : "Click the map to set the company location.");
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
            const options = { map, clickable: false, visible: false, strokeColor: "#1531a9",
                fillColor: "#1531a9", strokeWeight: 2 };
            area = new google.maps.Circle({ ...options, fillOpacity: 0.15 });
            point = new google.maps.Circle({ ...options, radius: 4, fillOpacity: 1 });
            map.addListener("click", event => {
                if (event.latLng) select(event.latLng.lat(), event.latLng.lng());
            });
            pick.disabled = false;
            pick.textContent = "Hide map";
            status("Click the map to set the company location. The circle shows the attendance radius.");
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
