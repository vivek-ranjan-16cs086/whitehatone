(() => {
    const form = document.getElementById("gps");
    const video = document.getElementById("punch-preview");
    const list = document.getElementById("punch-checks");
    const message = form.querySelector("p");
    const button = form.querySelector("button");
    const labels = {face: "Face match", location: "Office location", time: "Time and punch order"};
    function show(checks = {}) {
        list.hidden = false;
        for (const [key, label] of Object.entries(labels)) {
            const mark = checks[key] === true ? "✓ Passed" : checks[key] === false ? "✗ Failed" : "Unchecked";
            list.querySelector('[data-check="' + key + '"]').textContent = label + " — " + mark;
        }
    }
    async function capture() {
        if (!navigator.mediaDevices?.getUserMedia) throw new Error("Camera unavailable. Open the site over HTTPS with a supported browser.");
        let stream;
        try {
            stream = await navigator.mediaDevices.getUserMedia({video: {facingMode: "user"}, audio: false});
            video.srcObject = stream;
            video.hidden = false;
            await video.play();
            for (let seconds = 3; seconds > 0; seconds--) {
                message.textContent = "Center your face and look at the camera. Capturing in " + seconds + "…";
                await new Promise(resolve => setTimeout(resolve, 1000));
            }
            if (!video.videoWidth || video.readyState < 2) throw new Error();
            const scale = Math.min(1, 800 / Math.max(video.videoWidth, video.videoHeight));
            const canvas = document.createElement("canvas");
            canvas.width = Math.round(video.videoWidth * scale);
            canvas.height = Math.round(video.videoHeight * scale);
            canvas.getContext("2d").drawImage(video, 0, 0, canvas.width, canvas.height);
            return canvas.toDataURL("image/jpeg", 0.85).split(",")[1];
        } catch (error) {
            throw new Error(error.name === "NotAllowedError" ? "Camera access was denied. Allow access and retry."
                : "The camera could not capture a photo. Check that it is connected and available.");
        } finally {
            stream?.getTracks().forEach(track => track.stop());
            video.srcObject = null;
            video.hidden = true;
        }
    }
    function locate() {
        return new Promise((resolve, reject) => {
            if (!navigator.geolocation) return reject(new Error("Location is unavailable in this browser."));
            navigator.geolocation.getCurrentPosition(resolve, error => reject(new Error(
                error.code === 1 ? "Location access was denied. Allow access and retry." :
                error.code === 3 ? "Location lookup timed out. Please retry." : "Your device could not determine its location."
            )), {enableHighAccuracy: true, timeout: 15000, maximumAge: 0});
        });
    }
    form.addEventListener("submit", async event => {
        event.preventDefault();
        if (button.disabled) return;
        button.disabled = true;
        const action = button.textContent.trim();
        show();
        try {
            message.textContent = "Face the camera for your photo…";
            const data = new FormData(form);
            data.set("FaceImage", await capture());
            message.textContent = "Getting your location…";
            const {coords} = await locate();
            data.set("Latitude", coords.latitude);
            data.set("Longitude", coords.longitude);
            message.textContent = "Verifying attendance…";
            const response = await fetch(form.action, {
                method: "POST", body: data, headers: {Accept: "application/json"}, redirect: "manual"
            });
            if (response.status === 401) throw new Error("Your sign-in session is no longer valid. Sign in again to record attendance.");
            if (response.status === 403) throw new Error("Your account does not have permission to record attendance.");
            if (!response.headers.get("content-type")?.includes("application/json")) {
                throw new Error("The server could not confirm attendance. Refresh the attendance page and retry.");
            }
            const result = await response.json();
            if (!response.ok) {
                show(result.checks);
                message.textContent = result.message || action + " failed. Refresh the page and retry.";
                return;
            }
            window.location.reload();
        } catch (error) {
            message.textContent = action + ": " + (error instanceof TypeError ? "Connection failed. Retry to confirm attendance." : error.message);
        } finally {
            button.disabled = false;
        }
    });
})();
