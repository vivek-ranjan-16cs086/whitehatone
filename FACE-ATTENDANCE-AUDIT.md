# Face enrollment and attendance audit

## Findings

The captured incident stopped at the site's liveness-validation gate. The office and punch-order checks passed. “Face match — Unchecked” means the server had not computed a similarity score. The employee's production enrollment, capture and server logs were unavailable, so a separate report of a genuine below-threshold comparison remains undiagnosed.

The active matcher successfully compared separate public photographs of the same person after enrollment and retrieval. Two reproducible defects affected diagnosis and capture. The old negative tests accepted any attendance error, including a liveness configuration error before face comparison. The punch camera also sized its canvas once per burst and could stretch a frame if the video changed orientation mid-burst. Enrollment and punch capture now share frame sizing and JPEG encoding. The rotation defect is a possible contributor on phones. The recorded incident itself had stopped earlier.

## Workflow and technology

1. Employee self-enrollment uses the authenticated web account. HR enrollment resolves the employee's linked login. After consent, the browser sends frames to the enrollment camera controller. The controller checks one centered face, left and right turns, a closer frontal pose, and a steady final pose. It compares the later poses against the initial frame at cosine 0.50. Its short-lived ticket binds the authenticated operator, target and digest of the final JPEG. Saving consumes that ticket.
2. Both the enrollment and punch cameras request the front camera with a preferred 1280 × 720 resolution. Actual dimensions depend on the device. Both use the current video dimensions for every draw, preserve aspect ratio, cap the long side at 800 pixels and encode JPEG at quality 0.90. Both videos play inline. The enrollment preview has a CSS mirror. Canvas draws the underlying video without that CSS transformation. The punch preview uses the underlying orientation. Punches choose the clearest of five frames. Enrollment uses the precise last frame approved by the server.
3. On Windows x64 the local C# provider uses OpenCvSharp4 4.13.0.20260627. It decodes the JPEG/PNG in color, scales the long side to 640 and pads the bottom or right to 640 × 640. YuNet (face_detection_yunet_2023mar.onnx) requires a single face at detector threshold 0.85 and at least 65 pixels wide. Both workflows use the same five YuNet landmarks, estimated affine transform, and 112 × 112 aligned crop. OpenCV DNN swaps BGR to RGB, uses scale 1 and zero mean, then runs SFace (face_recognition_sface_2021dec.onnx). Models are loaded lazily and shared inference is serialized.
4. The local template contains an SFT1 marker and 128 float32 values. The clear payload is 516 bytes. ASP.NET Core Data Protection protects it for the linked account before EF writes hr_employee_details.ProtectedFace, a MySQL LONGBLOB. The server records enrollment time and operator separately. Legacy protected photographs pass through the same encoder when retrieved. The current encoder validates output type, dimensions and finite nonzero norm. Retrieval validates the marked template length. Stored vectors retain their original scale. Cosine comparison divides the dot product by both L2 norms. Finite similarity at or above 0.50 passes.
5. The web punch takes identity from the authenticated account claim. The bearer API takes it from the token subject. The server resolves the employee by UserId and retrieves the reference by that employee's primary key. It checks office distance and punch order, then calls the local verifier. The site-validation gate precedes inference. When enabled for a validated installation, MiniFASNet-V2 runs in Microsoft.ML.OnnxRuntime 1.20.1 on an expanded, unaligned 80 × 80 BGR face crop. Liveness must pass before SFace comparison. Only a successful verification permits the attendance write.
6. The repository also contains AWS Rekognition and HTTP DeepFace adapters. The attendance service currently requires an enabled ILocalFaceVerifier. The audited automatic attendance path uses the local models. The React Native client calls the same punch API using its native camera and GPS. The shared JavaScript capture change applies to web browsers.

## Verification results

| Check | Result |
| --- | --- |
| Enroll, clear EF tracking, reload reference, compare identical photograph | Cosine 1.0000, accepted |
| Compare a different photograph of the same person | Cosine 0.7300, accepted |
| Compare a different person's photograph | Cosine 0.0938, FaceMismatchError |
| Detector confidence for the three photographs in that order | 0.9454, 0.9506, 0.9242 |
| Use another account to open the protected reference | Rejected during unprotection |
| Blank frame | Zero faces, rejected during detection |
| Attendance verification with site validation pending | Rejected before comparison |
| Repeat stationary frame during enrollment | Stayed on first turn prompt |
| Camera in desktop Chrome and mobile viewport emulation | Synthetic 1280 × 720 stream produced 800 × 450 JPEGs in both |
| Reuse canvas after video dimensions change | 1280 × 720 → 800 × 450, 720 × 1280 → 450 × 800, 320 × 240 → 320 × 240 |
| General attendance and HTTP checks | Passed |
| MiniFASNet public labeled live/spoof pair | Live 0.9941, spoof 0.9647. Spoof incorrectly exceeded 0.95 |

Recognition fixtures were obama.jpg, obama2.jpg and biden.jpg from the public [face_recognition examples](https://github.com/ageitgey/face_recognition/tree/master/examples). The recognition check used two distinct employee accounts and an EF in-memory database. These tests establish functional behavior on the fixtures. They do not measure employee-population accuracy. Physical webcams, Android Chrome, iOS Safari, production MySQL rows and the hosted process were outside the executed tests. The liveness fixture failure still blocks unattended rollout.

## Changed files and diagnosis

| File | Change |
| --- | --- |
| Whitehatone.Endpoints/LocalFaceVerifier.cs | Development-only detector confidence, input dimensions, cosine score, threshold, decision, and liveness diagnostics. Added model presence and template shape checks. |
| Whitehatone.Web/Controllers/EnrollmentCameraController.cs | Development-only pose comparison score, threshold and decision. |
| Whitehatone.Web/wwwroot/js/camera-frame.js | Shared camera constraints, orientation-aware per-frame sizing and JPEG encoding. |
| Whitehatone.Web/wwwroot/js/face-camera.js and attendance.js | Use shared capture for enrollment and punches. |
| Whitehatone.Web/Views/Shared/_FaceCamera.cshtml and Views/Attendance/Index.cshtml | Load the shared helper before its consumers. |
| AttendanceChecks/Program.cs | Real inference, two-account enrollment, reload and explicit expected error for each negative test. |

In a Development process, use the server logs for Whitehatone.Endpoints.LocalFaceVerifier and Whitehatone.Web.Controllers.EnrollmentCameraController at Information level. A detector result alone only establishes that a face was found. A liveness stop with no cosine entry means the matcher was never reached. A cosine entry below 0.50 establishes an actual recognition rejection. The diagnostic entries contain no images, raw embeddings, account identifiers or protected templates. Run the recognition checks with:

```powershell
dotnet run --project AttendanceChecks -- --face-check reference.jpg second-photo-same-person.jpg other-person.jpg
```
