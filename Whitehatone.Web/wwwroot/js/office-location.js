(() => {
    "use strict";
    const form = document.getElementById("office-form"), save = form.querySelector("[type=submit]");
    const { Latitude: lat, Longitude: lng, RadiusMeters: radius } = form.elements;
    const locate = document.getElementById("locate-office");
    const block = document.getElementById("office-position");
    const loader = document.getElementById("office-loader");
    const message = document.getElementById("location-message");

    function status(text, error = false) {
        message.textContent = text;
        message.classList.toggle("office-error", error);
    }

    // The loader stays over both fields until they are filled in or the search failed.
    function busy(on) {
        loader.hidden = !on;
        locate.disabled = save.disabled = on;
        block.setAttribute("aria-busy", on);
    }

    const find = options => new Promise((resolve, reject) => navigator.geolocation.getCurrentPosition(resolve, reject, options));

    // Read-only fields are skipped by the browser's own required check.
    form.addEventListener("submit", event => {
        if (lat.value && lng.value) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        status("Click Use my location before saving.", true);
        locate.focus();
    }, true);

    locate.addEventListener("click", async () => {
        if (!navigator.geolocation) return status("This browser cannot find your location. Open this page on a phone.", true);
        busy(true);
        status("");
        try {
            let result;
            try { result = await find({ enableHighAccuracy: true, timeout: 12000 }); }
            catch (error) {
                if (error.code === error.PERMISSION_DENIED) throw error;
                // Computers without GPS often answer only the less exact request.
                result = await find({ enableHighAccuracy: false, timeout: 12000 });
            }
            const { latitude, longitude, accuracy } = result.coords, metres = Math.round(accuracy);
            lat.value = latitude.toFixed(6);
            lng.value = longitude.toFixed(6);
            if (metres > (radius.valueAsNumber || 100)) status("Location set, but only accurate to about " + metres + " metres. Use a phone at the company for a better result.", true);
            else status("Location set. Accurate to about " + metres + " metres.");
        } catch (error) {
            status(error.code === error.PERMISSION_DENIED ? "Allow location access for this website in the browser, then try again." :
                "Your location could not be found. Turn on location on this device and try again.", true);
        } finally { busy(false); }
    });
})();
