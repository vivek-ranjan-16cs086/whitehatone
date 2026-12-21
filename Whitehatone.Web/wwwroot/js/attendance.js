const form = document.getElementById("gps");
form.addEventListener("submit", event => {
    event.preventDefault();
    const message = form.querySelector("p");
    const button = form.querySelector("button");
    if (!navigator.geolocation) {
        message.textContent = "Location requires HTTPS and a supported browser.";
        return;
    }
    button.disabled = true;
    message.textContent = "Checking your location…";
    navigator.geolocation.getCurrentPosition(({coords}) => {
        form.elements.Latitude.value = coords.latitude;
        form.elements.Longitude.value = coords.longitude;
        form.submit();
    }, () => {
        message.textContent = "Location unavailable. Allow location access and try again.";
        button.disabled = false;
    }, {enableHighAccuracy:true, timeout:15000, maximumAge:0});
});
