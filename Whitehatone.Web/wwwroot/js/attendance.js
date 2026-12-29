(() => {
    const form = document.getElementById("gps");
    const video = document.getElementById("camera-feed");
    const canvas = document.getElementById("face-preview");
    const viewport = document.getElementById("camera-viewport");
    const image = document.getElementById("camera-image");
    const frameStatus = document.getElementById("camera-frame-status");
    const heading = document.getElementById("camera-step");
    const message = document.getElementById("camera-status");
    const scan = document.getElementById("face-scan");
    const button = document.getElementById("punch-button");
    const dashboardFeedback = document.getElementById("dashboard-punch-feedback");
    const cancel = document.getElementById("cancel-camera");
    const success = document.getElementById("punch-success");
    const successTitle = document.getElementById("punch-success-title");
    const successTime = document.getElementById("punch-success-time");
    const resultNote = document.getElementById("punch-result-note");
    const cameraStage = document.querySelector(".attendance-camera-stage");
    const camera = window.attendanceCamera;
    const faceOnly = form.dataset.faceOnly === "true";
    const scanTime = 3500;
    let captureSession;
    const shiftComplete = button.disabled;
    let cooldownUntil = 0;
    let cooldownTimer;

    const delay = milliseconds => new Promise(resolve => setTimeout(resolve, milliseconds));

    function setCooldown(seconds) {
        clearInterval(cooldownTimer);
        cooldownUntil = Date.now() + seconds * 1000;
        function update() {
            const remaining = Math.max(0, Math.ceil((cooldownUntil - Date.now()) / 1000));
            if (remaining === 0) {
                clearInterval(cooldownTimer);
                button.disabled = shiftComplete;
                setFrameState("idle");
                heading.textContent = "Ready to retry";
                message.textContent = "You can try face verification again.";
                if (dashboardFeedback) dashboardFeedback.textContent = message.textContent;
                return;
            }
            button.disabled = true;
            const minutes = Math.floor(remaining / 60);
            const time = String(minutes).padStart(2, "0") + ":" + String(remaining % 60).padStart(2, "0");
            setFrameState("failed", "Retry paused");
            heading.textContent = "Try again in " + time;
            message.textContent = "Face verification is temporarily paused. Please wait for the countdown.";
            if (dashboardFeedback) dashboardFeedback.textContent = heading.textContent + ". " + message.textContent;
        }
        update();
        cooldownTimer = setInterval(update, 1000);
    }

    function setFrameState(state, label) {
        camera.setFrameState(viewport, frameStatus, state, label);
    }
    function sizePreview() {
        camera.sizePreview(video, viewport, image);
    }
    video.addEventListener("resize", sizePreview);
    window.addEventListener("resize", sizePreview);

    // The line rises from the bottom of the photo to the top of the head. The photo may be letterboxed or cropped.
    function startScan(headTop) {
        const box = image.getBoundingClientRect();
        const fit = getComputedStyle(canvas).objectFit === "cover" ? Math.max : Math.min;
        const height = canvas.height * fit(box.width / canvas.width, box.height / canvas.height);
        const top = (box.height - height) / 2;
        const position = share => Math.min(100, Math.max(0, (top + share * height) / box.height * 100)) + "%";
        scan.style.setProperty("--scan-from", position(1));
        scan.style.setProperty("--scan-to", position(headTop ?? 0.1));
        scan.hidden = false;
        setFrameState("scanning", "Scanning");
        heading.textContent = "Scanning";
        message.textContent = "Please wait a moment.";
    }
    function stopCamera() {
        video.srcObject?.getTracks().forEach(track => track.stop());
        video.srcObject = null;
        video.hidden = true;
    }
    function resetPreview() {
        stopCamera();
        success.hidden = true;
        success.removeAttribute("data-result");
        cameraStage?.removeAttribute("data-complete");
        canvas.hidden = true;
        scan.hidden = true;
        image.style.width = image.style.height = "100%";
        setFrameState("idle");
    }
    cancel.onclick = () => {
        captureSession?.abort();
        resetPreview();
        heading.textContent = "Capture cancelled";
        message.textContent = "Click the attendance button when you are ready.";
    };
    window.addEventListener("pagehide", () => {
        captureSession?.abort();
        stopCamera();
        clearInterval(cooldownTimer);
    });

    async function readJson(response) {
        if (response.status === 401 || response.type === "opaqueredirect")
            throw new Error("Your sign-in session has expired. Sign in again.");
        if (response.status === 403) throw new Error("Your account does not have permission to record attendance.");
        if (!response.headers.get("content-type")?.includes("application/json"))
            throw new Error("The server could not confirm attendance. Refresh the page and retry.");
        const result = await response.json();
        if (response.status === 429 && result.retryAfterSeconds > 0) {
            const error = new Error(result.message);
            error.retryAfterSeconds = result.retryAfterSeconds;
            throw error;
        }
        return result;
    }

    // result: approved (green), pending (waits for HR) or failed.
    async function showResult(result, title, note, time) {
        cancel.hidden = true;
        scan.hidden = true;
        success.dataset.result = result;
        successTitle.textContent = title;
        successTime.textContent = time || "";
        resultNote.textContent = note;
        success.hidden = false;
        cameraStage.setAttribute("data-complete", "true");
        await delay(result === "pending" ? 3500 : 2200);
    }

    async function capture(signal) {
        if (!navigator.mediaDevices?.getUserMedia)
            throw new Error("Camera unavailable. Open the site over HTTPS with a supported browser.");
        let stream;
        try {
            stream = await camera.open();
            if (signal.aborted) return;
            video.srcObject = stream;
            video.hidden = false;
            setFrameState("searching");
            await video.play();
            if (signal.aborted) return;
            sizePreview();
            heading.textContent = "Face verification";
            message.textContent = "Center your face in the guide and look straight ahead.";
            const context = canvas.getContext("2d");
            const deadline = Date.now() + 135000;
            let ticket = "";
            function sampleFrame() {
                camera.draw(video, canvas, context);
                return camera.jpeg(canvas);
            }
            while (!signal.aborted && Date.now() < deadline) {
                await delay(160);
                if (signal.aborted) return;
                const encoded = sampleFrame();
                const data = new FormData();
                data.append("frame", encoded);
                data.append("requestId", form.elements.RequestId.value);
                data.append("checkIn", form.elements.CheckIn.value);
                data.append("ticket", ticket);
                data.append("__RequestVerificationToken", form.elements.__RequestVerificationToken.value);
                const response = await fetch(form.dataset.frameUrl, {
                    method: "POST", body: data, headers: {Accept: "application/json"}, redirect: "manual", signal
                });
                const result = await readJson(response);
                if (signal.aborted) return;
                if (!response.ok) throw new Error(result.message || "Camera verification is unavailable.");
                ticket = result.ticket || ticket;
                if (result.ready) {
                    // The canvas holds the accepted frame: it replaces the live picture while the scan runs.
                    stopCamera();
                    canvas.hidden = false;
                    return { photo: encoded, ticket, headTop: result.headTop };
                }
                setFrameState(result.inFrame && result.face !== false ? "ready" : "searching");
                message.textContent = result.message || "Center your face in the guide.";
            }
            if (!signal.aborted) throw new Error("Capture timed out. Center your face and try again.");
        } finally {
            stream?.getTracks().forEach(track => track.stop());
            stopCamera();
        }
    }

    function locate(maximumAge = 0) {
        return new Promise((resolve, reject) => {
            if (!navigator.geolocation) return reject(new Error("Location is unavailable in this browser."));
            navigator.geolocation.getCurrentPosition(resolve, error => reject(new Error(
                error.code === 1 ? "Location access was denied. Allow access and retry."
                : error.code === 3 ? "Location lookup timed out. Please retry." : "Your device could not determine its location."
            )), {enableHighAccuracy: true, timeout: 15000, maximumAge});
        });
    }

    form.addEventListener("submit", async event => {
        event.preventDefault();
        if (button.disabled) return;
        button.disabled = true;
        cancel.hidden = false;
        resetPreview();
        if (dashboardFeedback) {
            dashboardFeedback.textContent = "";
            form.hidden = false;
        }
        const session = new AbortController();
        captureSession = session;
        const action = button.textContent.trim();
        const clockIn = form.elements.CheckIn.value === "true";
        let recorded = false;
        // Wakes the GPS up, so that the position is ready when the scan needs it. Errors are reported there.
        if (!faceOnly) locate().catch(() => {});
        try {
            heading.textContent = "Opening camera";
            message.textContent = "Allow camera access to continue.";
            const captured = await capture(session.signal);
            if (session.signal.aborted || !captured) return;
            const started = Date.now();
            startScan(captured.headTop);
            // The server accepts the photo no sooner than two seconds after the face check.
            const [position] = await Promise.all([faceOnly ? null : locate(15000), delay(2200)]);
            if (session.signal.aborted) return;
            cancel.hidden = true;
            const data = new FormData(form);
            if (position) {
                data.set("Latitude", position.coords.latitude);
                data.set("Longitude", position.coords.longitude);
            }
            data.set("FaceImage", captured.photo);
            data.set("CaptureTicket", captured.ticket);
            const response = await fetch(form.action, {
                method: "POST", body: data, headers: {Accept: "application/json"}, redirect: "manual"
            });
            const result = await readJson(response);
            if (!response.ok) throw new Error(result.message || "Refresh the page and retry.");
            recorded = true;
            await delay(scanTime - (Date.now() - started));
            dashboardFeedback.textContent = result.message;
            if (result.pending) await showResult("pending", "Sent to HR for approval", result.reason, result.recordedAt);
            else await showResult("approved", "Approved", clockIn ? "You are clocked in." : "You are clocked out.", result.recordedAt);
            window.location.reload();
        } catch (error) {
            if (session.signal.aborted) return;
            if (error.retryAfterSeconds > 0) {
                setCooldown(error.retryAfterSeconds);
                await showResult("failed", "Verification paused", message.textContent);
                return;
            }
            setFrameState("failed");
            heading.textContent = action + " failed";
            message.textContent = error.name === "NotAllowedError" ? "Camera access was denied. Allow access and retry."
                : error instanceof TypeError ? "Connection failed. Retry to confirm attendance." : error.message;
            await showResult("failed", heading.textContent, message.textContent);
        } finally {
            cancel.hidden = true;
            captureSession = null;
            button.disabled = recorded || shiftComplete || cooldownUntil > Date.now();
            if (dashboardFeedback) {
                form.hidden = true;
                if (!recorded && cooldownUntil <= Date.now()) dashboardFeedback.textContent = heading.textContent + ". " + message.textContent;
                if (!button.disabled) button.focus({preventScroll:true});
            }
        }
    });
    const remaining = Number(form.dataset.retryAfter);
    if (remaining > 0) setCooldown(remaining);
})();
