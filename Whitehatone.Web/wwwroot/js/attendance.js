(() => {
    const form = document.getElementById("gps");
    const video = document.getElementById("punch-preview");
    const list = document.getElementById("punch-checks");
    const message = form.querySelector("p");
    const button = form.querySelector("button");
    const labels = {face: "Face match", location: "Office location", time: "Punch order"};
    function show(checks = {}) {
        list.hidden = false;
        for (const [key, label] of Object.entries(labels)) {
            const mark = checks[key] === true ? "✓ Passed" : checks[key] === false ? "✗ Failed" : "Not evaluated";
            list.querySelector('[data-check="' + key + '"]').textContent = label + " — " + mark;
        }
    }
    // Score the center of the preview, where the employee is prompted to look.
    function frameQuality(context, width, height) {
        const w = Math.max(2, Math.floor(width / 3));
        const h = Math.max(2, Math.floor(height / 2));
        const {data} = context.getImageData(Math.floor((width - w) / 2), Math.floor((height - h) / 2), w, h);
        let detail = 0, exposed = 0;
        for (let y = 1; y < h; y += 2) {
            for (let x = 1; x < w; x += 2) {
                const i = 4 * (y * w + x) + 1;
                if (data[i] > 12 && data[i] < 245) {
                    exposed++;
                    detail += Math.abs(data[i] - data[i - 4]) + Math.abs(data[i] - data[i - 4 * w]);
                }
            }
        }
        return exposed ? detail / (w * h) : 0;
    }
    async function capture() {
        if (!navigator.mediaDevices?.getUserMedia) throw new Error("Camera unavailable. Open the site over HTTPS with a supported browser.");
        let stream;
        try {
            stream = await window.attendanceCamera.open();
            video.srcObject = stream;
            video.hidden = false;
            await video.play();
            for (let seconds = 3; seconds > 0; seconds--) {
                message.textContent = "Center your face and look at the camera. Capturing in " + seconds + "…";
                await new Promise(resolve => setTimeout(resolve, 1000));
            }
            if (!video.videoWidth || video.readyState < 2) throw new Error();
            const canvas = document.createElement("canvas");
            const context = canvas.getContext("2d", {willReadFrequently: true});
            let bestScore = 0, bestPhoto;
            message.textContent = "Hold still while the camera selects a clear frame…";
            for (let frame = 0; frame < 5; frame++) {
                if (frame) await new Promise(resolve => setTimeout(resolve, 150));
                window.attendanceCamera.draw(video, canvas, context);
                const score = frameQuality(context, canvas.width, canvas.height);
                if (score > bestScore) {
                    bestScore = score;
                    bestPhoto = window.attendanceCamera.jpeg(canvas);
                }
            }
            if (bestPhoto) return bestPhoto;
            throw new RangeError("The preview is blank or poorly lit. Check the lens and face a light source.");
        } catch (error) {
            if (error instanceof RangeError) throw error;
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
        let shiftComplete = false;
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
            show(result.checks);
            message.textContent = result.message;
            form.elements.RequestId.value = result.requestId;
            form.elements.CheckIn.value = String(result.nextIn);
            button.textContent = result.nextIn ? "Clock in" : "Clock out";
            shiftComplete = result.nextIn && form.dataset.multiple === "false";
            const worked = Math.floor(result.workedMinutes / 60) + "h " + result.workedMinutes % 60 + "m";
            document.getElementById("today-status").textContent = result.status;
            document.getElementById("today-worked").textContent = worked;
            const row = document.querySelector('.hr td[data-value="' + result.dayNumber + '"]')?.parentElement;
            if (row) {
                row.cells[2].textContent = result.status + (result.late ? " · Late" : "");
                row.cells[3].textContent = worked;
                row.cells[3].dataset.value = result.workedMinutes;
                row.cells[4].textContent = result.punches;
            }
        } catch (error) {
            message.textContent = action + ": " + (error instanceof TypeError ? "Connection failed. Retry to confirm attendance." : error.message);
        } finally {
            button.disabled = shiftComplete;
        }
    });
})();
