# Face check models

Used by `Zed.Core/Faces/FaceMatcher.cs` (punch-in / punch-out selfie compared with the registered photo, on our server).
Copied to `FaceModels\` of each host that runs the check by `FaceCheck.targets`.

| File | Source | Licence |
|------|--------|---------|
| `face_detection_yunet_2023mar.onnx` (232,589 bytes, SHA-256 `8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4`) | OpenCV Zoo, `models/face_detection_yunet` (https://github.com/opencv/opencv_zoo) | MIT |
| `face_recognition_sface_2021dec.onnx` (38,696,353 bytes, SHA-256 `0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79`) | OpenCV Zoo, `models/face_recognition_sface` (https://github.com/opencv/opencv_zoo) | Apache-2.0 |

Downloaded 2026-12-04 (the Git LFS binaries, not pointers). The engine is OpenCvSharp4 + OpenCvSharp4.runtime.win
4.14.0.20261127 (Apache-2.0). OpenCV's suggested cosine threshold for SFace is 0.363 (the Admin's default).
