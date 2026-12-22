const form = document.getElementById("gps");
form.addEventListener("submit", event => {
    event.preventDefault();
    const message = form.querySelector("p");
    const button = form.querySelector("button");
    const action = form.elements.CheckIn.value === "true" ? "Clock-in" : "Clock-out";
    if (form.elements.FaceImage && !form.elements.FaceImage.value) {
        message.textContent = "Capture your photo first.";
        document.getElementById("start-camera").click();
        return;
    }
    if (!navigator.geolocation) {
        message.textContent = "Location requires HTTPS and a supported browser.";
        return;
    }
    button.disabled = true;
    message.textContent = "Checking your location…";
    navigator.geolocation.getCurrentPosition(async ({coords}) => {
        form.elements.Latitude.value = coords.latitude;
        form.elements.Longitude.value = coords.longitude;
        try {
            const response = await fetch(form.action, {
                method: "POST", body: new FormData(form),
                headers: { Accept: "application/json" }, redirect: "manual"
            });
            if (response.type === "opaqueredirect" || response.status === 401) {
                message.textContent = action + " failed. Sign in again to record attendance.";
            } else if (response.headers.get("content-type")?.includes("application/json")) {
                const result = await response.json();
                if (response.ok) {
                    window.location.reload();
                    return;
                }
                message.textContent = result.message || action + " failed. Please retry.";
            } else {
                message.textContent = action + " could not be confirmed. Please retry.";
            }
        } catch {
            message.textContent = action + " could not be confirmed. Check your connection and retry.";
        }
        button.disabled = false;
    }, () => {
        message.textContent = action + " failed. Allow location access and try again.";
        button.disabled = false;
    }, {enableHighAccuracy:true, timeout:15000, maximumAge:0});
});
