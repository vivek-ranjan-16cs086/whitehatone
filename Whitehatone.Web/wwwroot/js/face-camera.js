(() => {
    const video = document.getElementById("camera-feed");
    const canvas = document.getElementById("face-preview");
    const start = document.getElementById("start-camera");
    const cancel = document.getElementById("cancel-camera");
    const status = document.getElementById("camera-status");
    const stepLabel = document.getElementById("camera-step");
    const viewport = document.getElementById("camera-viewport");
    const cameraImage = document.getElementById("camera-image");
    const frameStatus = document.getElementById("camera-frame-status");
    const register = document.getElementById("register-face");
    const target = document.querySelector("#self-enrollment input[name=FaceImage]");
    let generation = 0;
    const form = start.closest("form");
    const ticket = form.elements.captureTicket;
    function setFrameState(state) {
        window.attendanceCamera.setFrameState(viewport, frameStatus, state);
    }
    function sizePreview() {
        window.attendanceCamera.sizePreview(video, viewport, cameraImage);
    }
    video.addEventListener("resize", sizePreview);
    window.addEventListener("resize", sizePreview);
    function stop() {
        generation++;
        video.srcObject?.getTracks().forEach(track => track.stop());
        video.srcObject = null;
        video.hidden = true;
        start.hidden = start.disabled = false;
    }
    function reset() {
        stop();
        target.value = "";
        ticket.value = "";
        canvas.width = 0;
        canvas.hidden = cancel.hidden = true;
        cameraImage.style.width = cameraImage.style.height = "100%";
        register.disabled = true;
        setFrameState("idle");
        stepLabel.textContent = "Ready to register";
        status.textContent = "Confirm consent, then open the camera.";
        start.textContent = "Open camera";
    }
    window.addEventListener("pagehide", reset);
    cancel.onclick = reset;
    start.onclick = async () => {
        reset();
        if (!form.querySelector('input[name="Consent"], input[name="consent"]')?.checked) {
            status.textContent = "Confirm enrollment consent before opening the camera.";
            return;
        }
        const subject = "self";
        const token = generation;
        start.disabled = true;
        start.textContent = "Opening camera…";
        cancel.hidden = false;
        cancel.textContent = "Cancel";
        try {
            const stream = await window.attendanceCamera.open();
            if (token !== generation) {
                stream.getTracks().forEach(track => track.stop());
                return;
            }
            video.srcObject = stream;
            video.hidden = false;
            setFrameState("searching");
            await video.play();
            if (token !== generation) return;
            sizePreview();
            start.textContent = "Camera active";
            const prompts = [
                "Face forward. Center your whole face in the preview.",
                "Slowly turn your head to either side and pause.",
                "Now slowly turn your head to the opposite side and pause.",
                "Return to the center and face the camera directly.",
                "Look directly into the camera and hold still for your registration photo."
            ];
            const deadline = Date.now() + 180000;
            let serviceRetries = 0;
            let displayedStep = -1;
            for (let index = 0; index < prompts.length;) {
                const prompt = prompts[index];
                if (displayedStep !== index) {
                    stepLabel.textContent = `Step ${index + 1} of ${prompts.length}`;
                    status.textContent = prompt;
                    displayedStep = index;
                }
                await new Promise(resolve => setTimeout(resolve, 850));
                if (token !== generation) return;
                if (Date.now() > deadline) throw new Error("Capture timed out. Open the camera and try again.");
                const encoded = readFrame();
                const data = new FormData();
                data.append("frame", encoded);
                data.append("step", String(index));
                data.append("target", subject);
                data.append("ticket", ticket.value);
                data.append("__RequestVerificationToken", form.elements.__RequestVerificationToken.value);
                const response = await fetch(ticket.dataset.frameUrl, {
                    method:"POST", body:data, headers:{Accept:"application/json"}, redirect:"manual"
                });
                if (token !== generation) return;
                if (response.status === 503) {
                    if (++serviceRetries > 3) throw new Error("Camera verification is temporarily unavailable (503). Try opening the camera again shortly.");
                    status.textContent = "Camera verification is temporarily busy. Retrying…";
                    await new Promise(resolve => setTimeout(resolve, 1500 * serviceRetries));
                    if (token !== generation) return;
                    // A proxy can return 503 after the server has already advanced a step.
                    ticket.value = "";
                    index = 0;
                    displayedStep = -1;
                    continue;
                }
                if (response.type === "opaqueredirect")
                    throw new Error("The camera request was redirected. Refresh the employee page and retry.");
                if (response.status === 401)
                    throw new Error("Sign in to continue face enrollment.");
                if (response.status === 403) throw new Error("Your account cannot enroll this employee.");
                if (!response.headers.get("content-type")?.includes("application/json")) {
                    if (response.status === 400) throw new Error("The enrollment request expired or was invalid. Refresh the page and retry.");
                    if (response.status === 413) throw new Error("This camera frame is too large. Try a lower camera resolution.");
                    throw new Error("The camera verification service returned an unexpected response (HTTP " + response.status + "). Contact your administrator.");
                }
                const result = await response.json();
                if (token !== generation) return;
                if (!response.ok) throw new Error(result.message || "Camera verification unavailable. Try again.");
                setFrameState(result.inFrame ? "ready" : "searching");
                if (result.accepted) {
                    ticket.value = result.ticket;
                    if (++index === prompts.length) capturePhoto(encoded);
                } else {
                    status.textContent = result.message || (result.inFrame ? prompt : "Move your face into the center of the guide.");
                    if (token !== generation) return;
                }
            }
        } catch (error) {
            if (token !== generation) return;
            reset();
            status.textContent = error.name === "NotAllowedError" ? "Allow camera access to register your face." : error.message;
        }
    };
    function readFrame() {
        window.attendanceCamera.draw(video, canvas, canvas.getContext("2d"));
        return window.attendanceCamera.jpeg(canvas);
    }
    function capturePhoto(encoded) {
        stop();
        target.value = encoded;
        canvas.hidden = false;
        register.disabled = false;
        setFrameState("captured");
        stepLabel.textContent = "All 5 steps completed";
        start.textContent = "Retake photo";
        cancel.textContent = "Discard";
        status.textContent = "Photo ready. Confirm consent and save to enroll.";
    }
})();
