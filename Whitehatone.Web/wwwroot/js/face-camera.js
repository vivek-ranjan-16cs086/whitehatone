(() => {
    const video = document.getElementById("camera-feed");
    const canvas = document.getElementById("face-preview");
    const start = document.getElementById("start-camera");
    const cancel = document.getElementById("cancel-camera");
    const status = document.getElementById("camera-status");
    const file = document.querySelector(".employee-form input[name=photo]");
    const target = file || document.querySelector("#gps input[name=FaceImage], #self-enrollment input[name=FaceImage]");
    let generation = 0;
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
            for (const [index, prompt] of prompts.entries()) {
                status.textContent = `Step ${index + 1} of ${prompts.length}. ${prompt}`;
                await new Promise(resolve => setTimeout(resolve, 3000));
                if (token !== generation) return;
            }
            capturePhoto();
        } catch {
            if (token !== generation) return;
            reset();
            status.textContent = "Allow camera access over HTTPS or contact HR.";
        }
    };
    function capturePhoto() {
        if (!video.videoWidth || video.readyState < 2) throw new Error("Camera frame unavailable");
        const scale = Math.min(1, 800 / Math.max(video.videoWidth, video.videoHeight));
        canvas.width = Math.round(video.videoWidth * scale);
        canvas.height = Math.round(video.videoHeight * scale);
        canvas.getContext("2d").drawImage(video, 0, 0, canvas.width, canvas.height);
        const encoded = canvas.toDataURL("image/jpeg", 0.85).split(",")[1];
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
