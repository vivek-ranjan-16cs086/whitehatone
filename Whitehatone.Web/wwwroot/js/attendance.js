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
    const resultNote = document.getElementById("punch-result-note");
    const cameraStage = document.querySelector(".attendance-camera-stage");
    const camera = window.attendanceCamera;
    const faceOnly = form.dataset.faceOnly === "true";
    const checkKeys = ["time", "location", "face", "liveness"];
    let checkStates = {};
    let captureSession;
    let shiftComplete = button.disabled;
    let cooldownUntil = 0;
    let cooldownTimer;
    let lastSpoken = "";

    function speak(prompt, key = prompt) {
        if (!("speechSynthesis" in window) || !prompt || key === lastSpoken) return Promise.resolve();
        lastSpoken = key;
        return new Promise(resolve => {
            const done = () => { clearTimeout(timeout); resolve(); };
            const timeout = setTimeout(done, 9000);
            try {
                window.speechSynthesis.cancel();
                const utterance = new SpeechSynthesisUtterance(prompt);
                utterance.lang = "en-IN";
                utterance.rate = 0.9;
                const indianVoice = window.speechSynthesis.getVoices().find(voice =>
                    voice.lang?.toLowerCase().replace("_", "-").startsWith("en-in"));
                if (indianVoice) utterance.voice = indianVoice;
                utterance.onend = utterance.onerror = done;
                window.speechSynthesis.speak(utterance);
            } catch { done(); }
        });
    }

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

    function show(checks = null) {
        if (checks === null) checkStates = {};
        else for (const key of checkKeys) {
            if (checks[key] !== undefined && checks[key] !== null) checkStates[key] = checks[key];
        }
        for (const key of checkKeys) {
            const state = key === "location" && faceOnly ? "skipped"
                : checkStates[key] === true ? "passed" : checkStates[key] === false ? "failed" : "pending";
            const item = list.querySelector('[data-check="' + key + '"]');
            item.dataset.state = state;
            item.querySelector("strong").textContent = {skipped:"Skipped (test)", passed:"Passed", failed:"Failed", pending:"Pending"}[state];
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
        success.removeAttribute("data-result");
        cameraStage?.removeAttribute("data-complete");
        canvas.hidden = true;
        image.style.width = image.style.height = "100%";
        setFrameState("idle");
    }
    cancel.onclick = () => {
        captureSession?.abort();
        window.speechSynthesis?.cancel();
        resetPreview();
        heading.textContent = "Capture cancelled";
        message.textContent = "Click the attendance button when you are ready.";
    };
    window.addEventListener("pagehide", () => {
        captureSession?.abort();
        window.speechSynthesis?.cancel();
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

    async function preflight(url, data, signal) {
        const response = await fetch(url, {method:"POST", body:data, headers:{Accept:"application/json"}, redirect:"manual", signal});
        const result = await readJson(response);
        if (!response.ok || !result.passed) throw new Error(result.message || "Attendance verification failed.");
    }

    async function showResult(passed, title, note, time, audioPrompt) {
        cancel.hidden = true;
        success.dataset.result = passed ? "passed" : "failed";
        successTitle.textContent = title;
        successTime.textContent = time || "";
        if (resultNote) resultNote.textContent = note;
        success.hidden = false;
        cameraStage?.setAttribute("data-complete", "true");
        await Promise.all([delay(2200), speak(audioPrompt, passed ? "result-success" : "result-failed")]);
    }

    async function capture(signal) {
        if (!navigator.mediaDevices?.getUserMedia)
            throw new Error("Camera unavailable. Open the site over HTTPS with a supported browser.");
        let stream;
        let blinkTimer;
        const blinkFrames = [];
        function stopBlinkFrames() {
            clearInterval(blinkTimer);
            blinkTimer = undefined;
            blinkFrames.length = 0;
        }
        try {
            stream = await camera.open();
            if (signal.aborted) return;
            video.srcObject = stream;
            video.hidden = false;
            setFrameState("searching");
            await video.play();
            if (signal.aborted) return;
            sizePreview();
            heading.textContent = "Live check 1 of 5";
            message.textContent = "Center your face in the guide and look straight ahead.";
            void speak("Look straight at the camera.", "step-1");
            const context = canvas.getContext("2d");
            const deadline = Date.now() + 135000;
            let ticket = "";
            let matchedAnnounced = false;
            let currentAction = "match";
            function sampleFrame() {
                camera.draw(video, canvas, context);
                return camera.jpeg(canvas);
            }
            function startBlinkFrames() {
                if (blinkTimer !== undefined) return;
                blinkTimer = setInterval(() => {
                    if (signal.aborted) return;
                    try {
                        blinkFrames.push({encoded:sampleFrame(), at:Date.now()});
                        if (blinkFrames.length > 8) blinkFrames.shift();
                    } catch { /* Wait for the next available video frame. */ }
                }, 100);
            }
            while (!signal.aborted && Date.now() < deadline) {
                await delay(currentAction === "blink" ? 80 : 160);
                if (signal.aborted) return;
                while (blinkFrames.length && Date.now() - blinkFrames[0].at > 1200) blinkFrames.shift();
                const encoded = blinkFrames.shift()?.encoded || sampleFrame();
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
                if (result.action && result.action !== currentAction) {
                    stopBlinkFrames();
                    currentAction = result.action;
                    if (currentAction === "blink") startBlinkFrames();
                }
                const totalSteps = result.totalSteps || 5;
                const liveStep = Math.min(result.step, totalSteps);
                heading.textContent = result.action === "finish" ? "Finishing live check" : `Live check ${liveStep} of ${totalSteps}`;
                setFrameState(result.inFrame ? "ready" : "searching");
                message.textContent = result.message || "Center your face in the guide.";
                const prompts = {
                    left: "Turn your head slightly left.",
                    right: "Turn your head slightly right.",
                    straight: "Look straight at the camera.",
                    blink: "Look straight and blink once, slowly.",
                    finish: "Look straight briefly to finish verification."
                };
                show({face: result.face, liveness: result.liveness});
                if (result.face === false || result.liveness === false) setFrameState("searching", result.face === false ? "Face mismatch" : "Liveness pending");
                if (!matchedAnnounced && result.face === true) {
                    matchedAnnounced = true;
                    void speak("Face matched. Now verifying liveness and anti-spoofing. " + (prompts[result.action] || ""), result.action);
                } else if (!result.ready && prompts[result.action] && result.face === true) {
                    void speak(prompts[result.action], result.action);
                }
                if (result.ready) {
                    canvas.hidden = false;
                    setFrameState("captured");
                    return { photo: encoded, ticket };
                }
            }
            if (!signal.aborted) throw new Error("Capture timed out. Center your face and try again.");
        } finally {
            stopBlinkFrames();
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
        let activeCheck = "time";
        lastSpoken = "";
        show();
        try {
            const data = new FormData(form);
            heading.textContent = "Checking time";
            message.textContent = "Verifying your attendance punch order.";
            void speak("Checking attendance time.", "preflight-time");
            await preflight(form.dataset.timeUrl, data, session.signal);
            if (session.signal.aborted) return;
            show({time:true});
            activeCheck = "location";
            heading.textContent = "Checking location";
            message.textContent = "Verifying your assigned office location.";
            if (!faceOnly) {
                const {coords} = await locate();
                if (session.signal.aborted) return;
                data.set("Latitude", coords.latitude);
                data.set("Longitude", coords.longitude);
                await preflight(form.dataset.locationUrl, data, session.signal);
                if (session.signal.aborted) return;
                show({location:true});
            }
            activeCheck = "face";
            heading.textContent = "Opening camera";
            message.textContent = "Allow camera access to continue.";
            const captured = await capture(session.signal);
            if (session.signal.aborted || !captured) return;
            cancel.hidden = true;
            data.set("FaceImage", captured.photo);
            data.set("CaptureTicket", captured.ticket);
            activeCheck = "liveness";
            heading.textContent = "Verifying attendance";
            message.textContent = "Saving your verified attendance.";
            const response = await fetch(form.action, {
                method: "POST", body: data, headers: {Accept: "application/json"}, redirect: "manual"
            });
            const result = await readJson(response);
            show(result.checks);
            if (!response.ok) {
                setFrameState("failed", result.checks?.liveness === false ? "Live check failed" : result.checks?.face === false ? "Face verification failed" : "Attendance failed");
                heading.textContent = action + " failed";
                message.textContent = result.message || "Refresh the page and retry.";
                await showResult(false, "Verification failed", message.textContent, "", "Verification failed. Please try again.");
                return;
            }
            if (dashboardFeedback) {
                recorded = true;
                const clockedIn = action.toLowerCase() === "clock in";
                const title = clockedIn ? "Clocked in successfully" : "Clocked out successfully";
                dashboardFeedback.textContent = result.message || title;
                await showResult(true, title, "Liveness and anti-spoofing verified.", result.recordedAt,
                    "Liveness verified. " + title + ".");
                window.location.reload();
                return;
            }
            setFrameState("captured", "Face matched");
            successTitle.textContent = action.toLowerCase() === "clock in" ? "Clocked in successfully" : "Clocked out successfully";
            successTime.textContent = result.recordedAt;
            success.hidden = false;
            cameraStage?.setAttribute("data-complete", "true");
            form.elements.RequestId.value = result.requestId;
            form.elements.CheckIn.value = String(result.nextIn);
            button.textContent = result.nextIn ? "Clock In" : "Clock Out";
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
            if (activeCheck === "face" && checkStates.face === true) activeCheck = "liveness";
            show({[activeCheck]:false});
            if (error.retryAfterSeconds > 0) {
                setCooldown(error.retryAfterSeconds);
                await showResult(false, "Verification paused", message.textContent, "", "Verification failed. Please try again later.");
                return;
            }
            setFrameState("failed");
            heading.textContent = action + " failed";
            message.textContent = error.name === "NotAllowedError" ? "Camera access was denied. Allow access and retry."
                : error instanceof TypeError ? "Connection failed. Retry to confirm attendance." : error.message;
            await showResult(false, activeCheck === "time" ? "Time check failed" : activeCheck === "location" ? "Location check failed" : "Verification failed",
                message.textContent, "", "Verification failed. Please try again.");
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
