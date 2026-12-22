import hmac
import os
import threading

os.environ["OPENCV_IO_MAX_IMAGE_PIXELS"] = "16000000"
import cv2
import numpy as np
from deepface import DeepFace
from fastapi import FastAPI, Header, HTTPException, Request

app = FastAPI(docs_url=None, redoc_url=None)
token = os.environ["FACE_SERVICE_TOKEN"]
if len(token) < 32:
    raise RuntimeError("Configure a service token of at least 32 characters.")
gate = threading.Lock()


def embed(photo):
    try:
        frame = cv2.imdecode(np.frombuffer(photo, np.uint8), cv2.IMREAD_COLOR)
    except cv2.error:
        frame = None
    if frame is None:
        raise HTTPException(422, "Invalid image.")
    try:
        faces = DeepFace.represent(frame, model_name="SFace", detector_backend="opencv",
                                   enforce_detection=True, align=True)
    except ValueError as error:
        if "face could not be detected" in str(error).lower():
            raise HTTPException(422, "No face detected.") from None
        raise
    if len(faces) != 1:
        raise HTTPException(422, "Exactly one face is required.")
    vector = np.asarray(faces[0]["embedding"], dtype="<f4")
    if vector.shape != (128,) or not np.isfinite(vector).all() or not np.linalg.norm(vector):
        raise HTTPException(503, "Recognition unavailable.")
    return vector.tobytes()


@app.post("/v1/embedding")
async def embedding(request: Request, authorization: str = Header(default="")):
    from fastapi.responses import Response
    from starlette.concurrency import run_in_threadpool

    if not hmac.compare_digest(authorization.encode(), ("Bearer " + token).encode()):
        raise HTTPException(401)
    if not gate.acquire(blocking=False):
        raise HTTPException(503, "Recognition busy.")
    try:
        photo = bytearray()
        async for chunk in request.stream():
            if len(photo) + len(chunk) > 2097152:
                raise HTTPException(413)
            photo.extend(chunk)
        if not photo.startswith((b"\xff\xd8\xff", b"\x89PNG\r\n\x1a\n")):
            raise HTTPException(422, "Use a JPEG or PNG photo.")
        result = await run_in_threadpool(embed, photo)
        return Response(result, media_type="application/octet-stream", headers={"Cache-Control": "no-store"})
    finally:
        gate.release()
