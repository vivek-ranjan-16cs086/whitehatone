(() => {
    const video = document.getElementById("camera-feed");
    const canvas = document.getElementById("face-preview");
    const start = document.getElementById("start-camera");
    const cancel = document.getElementById("cancel-camera");
    const status = document.getElementById("camera-status");
    const file = document.querySelector(".employee-form input[name=photo]");
    const target = file || document.querySelector("#gps input[name=FaceImage], #self-enrollment input[name=FaceImage]");
    let generation = 0;
    const form = start.closest("form");
    const ticket = form.elements.captureTicket;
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
        status.textContent = "";
        start.textContent = "Open camera";
    }
    if (file) file.onchange = () => {
        stop();
        canvas.hidden = cancel.hidden = true;
        status.textContent = "";
    };
    window.addEventListener("pagehide", reset);
    cancel.onclick = reset;
    start.onclick = async () => {
        reset();
        if (!form.querySelector('input[name="Consent"], input[name="consent"]')?.checked) {
            status.textContent = "Confirm enrollment consent before opening the camera.";
            return;
        }
        const subject = file ? form.elements.Email.value.trim().toUpperCase() : "self";
        if (!subject) {
            status.textContent = "Enter the employee login email before starting the camera.";
            return;
        }
        const token = generation;
        start.disabled = true;
        cancel.hidden = false;
        cancel.textContent = "Cancel";
        try {
            const stream = await navigator.mediaDevices.getUserMedia({video:{facingMode:"user"}, audio:false});
            if (token !== generation) {
                stream.getTracks().forEach(track => track.stop());
                return;
            }
            video.srcObject = stream;
            video.hidden = false;
            await video.play();
            if (token !== generation) return;
            start.hidden = true;
            const prompts = [
                "Face forward. Center your whole face in the preview.",
                "Slowly turn your head to your left.",
                "Now slowly turn your head to your right.",
                "Face forward again and move a little closer. Keep your chin and forehead in view.",
                "Look directly into the camera and hold still for your registration photo."
            ];
            const deadline = Date.now() + 110000;
            for (let index = 0; index < prompts.length;) {
                const prompt = `Step ${index + 1} of 5. ${prompts[index]}`;
                status.textContent = prompt;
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
                const response = await fetch(ticket.dataset.frameUrl, {method:"POST", body:data});
                if (token !== generation) return;
                const result = await response.json();
                if (token !== generation) return;
                if (!response.ok) throw new Error(result.message || "Camera verification unavailable. Try again.");
                if (result.accepted) {
                    ticket.value = result.ticket;
                    if (++index === prompts.length) capturePhoto(encoded);
                } else if (result.message) {
                    status.textContent = prompt + " " + result.message;
                    await new Promise(resolve => setTimeout(resolve, 900));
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
        if (!video.videoWidth || video.readyState < 2) throw new Error("Camera frame unavailable");
        const scale = Math.min(1, 800 / Math.max(video.videoWidth, video.videoHeight));
        canvas.width = Math.round(video.videoWidth * scale);
        canvas.height = Math.round(video.videoHeight * scale);
        canvas.getContext("2d").drawImage(video, 0, 0, canvas.width, canvas.height);
        return canvas.toDataURL("image/jpeg", 0.85).split(",")[1];
    }
    function capturePhoto(encoded) {
        stop();
        if (file) {
            try {
                const transfer = new DataTransfer();
                const bytes = Uint8Array.from(atob(encoded), c => c.charCodeAt(0));
                transfer.items.add(new File([bytes], "portrait.jpg", {type:"image/jpeg"}));
                file.files = transfer.files;
            } catch {
                reset();
                status.textContent = "Try camera capture in a current browser.";
                return;
            }
        } else target.value = encoded;
        canvas.hidden = false;
        start.textContent = "Retake photo";
        cancel.textContent = "Discard";
        status.textContent = file || target.form.id === "self-enrollment" ? "Photo ready. Confirm consent and save to enroll." : "Photo ready. Submit attendance below.";
    }
})();
