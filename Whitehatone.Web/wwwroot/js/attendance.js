(() => {
    const form = document.getElementById("gps");
    const video = document.getElementById("camera-feed");
    const canvas = document.getElementById("face-preview");
    const viewport = document.getElementById("camera-viewport");
    const image = document.getElementById("camera-image");
    const frameStatus = document.getElementById("camera-frame-status");
    const heading = document.getElementById("camera-step");
    const message = document.getElementById("camera-status");
    const list = document.getElementById("punch-checks");
    const button = document.getElementById("punch-button");
    const dashboardFeedback = document.getElementById("dashboard-punch-feedback");
    const cancel = document.getElementById("cancel-camera");
    const success = document.getElementById("punch-success");
    const successTitle = document.getElementById("punch-success-title");
    const successTime = document.getElementById("punch-success-time");
    const cameraStage = document.querySelector(".attendance-camera-stage");
    const camera = window.attendanceCamera;
    const faceOnly = form.dataset.faceOnly === "true";
    const checkKeys = ["face", "liveness", "location", "time"];
    let captureSession;
    let shiftComplete = button.disabled;
    let cooldownUntil = 0;
    let cooldownTimer;
    let lastSpoken = "";

    function speak(messageText) {
        if (!("speechSynthesis" in window) || !messageText) return;
        const prompt = /turn.*left/i.test(messageText) ? "Turn left"
            : /turn.*right/i.test(messageText) ? "Turn right"
            : /(look straight ahead|center)/i.test(messageText) ? "Center" : null;
        if (!prompt || prompt === lastSpoken) return;
        lastSpoken = prompt;
        window.speechSynthesis.cancel();
        const utterance = new SpeechSynthesisUtterance(prompt);
        utterance.lang = "en-IN";
        utterance.rate = 0.9;
        const indianVoice = window.speechSynthesis.getVoices().find(voice =>
            voice.lang?.toLowerCase().replace("_", "-").startsWith("en-in"));
        if (indianVoice) utterance.voice = indianVoice;
        window.speechSynthesis.speak(utterance);
    }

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

    function show(checks = {}) {
        for (const key of checkKeys) {
            const state = key === "location" && faceOnly ? "skipped"
                : checks[key] === true ? "passed" : checks[key] === false ? "failed" : "pending";
            const item = list.querySelector('[data-check="' + key + '"]');
            item.dataset.state = state;
            item.querySelector("strong").textContent = {skipped:"Skipped (test)", passed:"✓ Passed", failed:"✗ Failed", pending:"Pending"}[state];
        }
    }
    function stopCamera() {
        video.srcObject?.getTracks().forEach(track => track.stop());
        video.srcObject = null;
        video.hidden = true;
    }
    function resetPreview() {
        stopCamera();
        success.hidden = true;
        cameraStage?.removeAttribute("data-complete");
        canvas.hidden = true;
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
            heading.textContent = "Position your face";
            message.textContent = "Center your face in the guide and look straight ahead.";
            const context = canvas.getContext("2d");
            const deadline = Date.now() + 135000;
            let ticket = "";
            while (!signal.aborted && Date.now() < deadline) {
                await new Promise(resolve => setTimeout(resolve, 650));
                if (signal.aborted) return;
                camera.draw(video, canvas, context);
                const encoded = camera.jpeg(canvas);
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
                heading.textContent = `Live check ${result.ready ? 3 : Math.min(result.step, 3)} of 3`;
                setFrameState(result.inFrame ? "ready" : "searching");
                message.textContent = result.message || "Center your face in the guide.";
                speak(message.textContent);
                show({face: result.face, liveness: result.liveness});
                if (result.ready) {
                    canvas.hidden = false;
                    setFrameState("captured");
                    return { photo: encoded, ticket };
                }
            }
            if (!signal.aborted) throw new Error("Capture timed out. Center your face and try again.");
        } finally {
            stream?.getTracks().forEach(track => track.stop());
            stopCamera();
        }
    }

    function locate() {
        return new Promise((resolve, reject) => {
            if (!navigator.geolocation) return reject(new Error("Location is unavailable in this browser."));
            navigator.geolocation.getCurrentPosition(resolve, error => reject(new Error(
                error.code === 1 ? "Location access was denied. Allow access and retry."
                : error.code === 3 ? "Location lookup timed out. Please retry." : "Your device could not determine its location."
            )), {enableHighAccuracy: true, timeout: 15000, maximumAge: 0});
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
        let recorded = false;
        show();
        try {
            heading.textContent = "Opening camera";
            message.textContent = "Allow camera access to continue.";
            const data = new FormData(form);
            const captured = await capture(session.signal);
            if (session.signal.aborted || !captured) return;
            cancel.hidden = true;
            data.set("FaceImage", captured.photo);
            data.set("CaptureTicket", captured.ticket);
            if (!faceOnly) {
                heading.textContent = "Checking location";
                message.textContent = "Getting your location…";
                const {coords} = await locate();
                data.set("Latitude", coords.latitude);
                data.set("Longitude", coords.longitude);
            }
            heading.textContent = "Verifying attendance";
            message.textContent = "Checking your face…";
            const response = await fetch(form.action, {
                method: "POST", body: data, headers: {Accept: "application/json"}, redirect: "manual"
            });
            const result = await readJson(response);
            show(result.checks);
            if (!response.ok) {
                setFrameState("failed", result.checks?.liveness === false ? "Live check failed" : result.checks?.face === false ? "Face verification failed" : "Attendance failed");
                heading.textContent = action + " failed";
                message.textContent = result.message || "Refresh the page and retry.";
                return;
            }
            if (dashboardFeedback) {
                recorded = true;
                dashboardFeedback.textContent = result.message || "Attendance recorded successfully.";
                window.location.reload();
                return;
            }
            setFrameState("captured", "Face matched");
            successTitle.textContent = action === "Clock in" ? "Clocked in successfully" : "Clocked out successfully";
            successTime.textContent = result.recordedAt;
            success.hidden = false;
            cameraStage?.setAttribute("data-complete", "true");
            form.elements.RequestId.value = result.requestId;
            form.elements.CheckIn.value = String(result.nextIn);
            button.textContent = result.nextIn ? "Clock in" : "Clock out";
            shiftComplete = result.nextIn && form.dataset.multiple === "false";
            heading.textContent = shiftComplete ? "Shift completed" : result.nextIn ? "Ready for clock-in" : "Ready for clock-out";
            message.textContent = shiftComplete ? "Your shift attendance is complete." : "Use the button when you are ready for your next punch.";
            const worked = Math.floor(result.workedMinutes / 60) + "h " + result.workedMinutes % 60 + "m";
            document.getElementById("today-status").textContent = result.status;
            document.getElementById("today-worked").textContent = worked;
            document.querySelector('.attendance-history')?.dispatchEvent(
                new CustomEvent('attendance:punch', {detail: {...result, worked}}));
            document.querySelector('.attendance-punch-details table')?.dispatchEvent(
                new CustomEvent('attendance:punch', {detail: {...result, worked}}));
        } catch (error) {
            if (session.signal.aborted) return;
            if (error.retryAfterSeconds > 0) {
                setCooldown(error.retryAfterSeconds);
                return;
            }
            setFrameState("failed");
            heading.textContent = action + " failed";
            message.textContent = error.name === "NotAllowedError" ? "Camera access was denied. Allow access and retry."
                : error instanceof TypeError ? "Connection failed. Retry to confirm attendance." : error.message;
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
