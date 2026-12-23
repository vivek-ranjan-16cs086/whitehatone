// Draw the actual video pixels. CSS mirroring affects the preview only.
window.attendanceCamera = {
    open() {
        return navigator.mediaDevices.getUserMedia({
            video: { facingMode: { ideal: "user" }, width: { ideal: 1280 }, height: { ideal: 720 } },
            audio: false
        });
    },
    draw(video, canvas, context) {
        if (video.readyState < 2 || !video.videoWidth || !video.videoHeight)
            throw new Error("Camera frame unavailable. Wait for the preview and retry.");
        const scale = Math.min(1, 800 / Math.max(video.videoWidth, video.videoHeight));
        const width = Math.round(video.videoWidth * scale);
        const height = Math.round(video.videoHeight * scale);
        if (canvas.width !== width) canvas.width = width;
        if (canvas.height !== height) canvas.height = height;
        context.drawImage(video, 0, 0, width, height);
    },
    jpeg(canvas) {
        return canvas.toDataURL("image/jpeg", 0.9).split(",")[1];
    }
};
