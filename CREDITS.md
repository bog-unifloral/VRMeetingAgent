# Credits

This project uses the third-party assets and software below. The 3D models with a CC BY 4.0 license require this attribution.

## A note on licenses

The Renderpeople characters and the Adobe Mixamo animations below are in this repository only so that the prototype runs as-is. Their licenses may not allow redistribution of the raw files. If you reuse this project, download them from Renderpeople and Mixamo under your own account. If you are a rights holder and want a file removed, open an issue.

## 3D models (CC BY 4.0)

License: https://creativecommons.org/licenses/by/4.0/. The models are used as downloaded, except for scale and placement in the scene.

| Model | Author | Source | Used as |
| --- | --- | --- | --- |
| Bluetooth speaker | Torquil Trapp | https://sketchfab.com/3d-models/bluetooth-speaker-46de470184894e2783548e9576dcb17e | Kit, the meeting helper on the table |
| Whiteboard | EwanLejkowski | https://sketchfab.com/3d-models/whiteboard-1675efa75ddd4609960f7a3b08349e28 | Room prop |
| H965 Rolling Stand for DTEN D7 55-inch | Heckler | https://sketchfab.com/3d-models/h965-rolling-stand-for-dten-d7-55-inch-e14c84ad7e554695bdd1816453e68a6c | Room prop |

## Office room

| Asset | Source | Notes |
| --- | --- | --- |
| Office+1 (office interior) | TODO: add source and author | Trimmed in Blender to the meeting area (`Assets/assets for build/office/office_meeting.fbx`). New materials and textures were made for Unity. |

## People and animation

| Asset | Source | Used as |
| --- | --- | --- |
| rp_sophia_animated_003 | Renderpeople free models, https://renderpeople.com | Maya |
| rp_nathan_animated_003 | Renderpeople free models, https://renderpeople.com | Jordan |
| rp_manuel_animated_001 | Renderpeople free models, https://renderpeople.com | The participant's body |
| Sitting Idle, Sitting Talking, Sitting And Pointing, Sitting Disbelief, Thoughtful Head Nod | Adobe Mixamo, https://www.mixamo.com | Seated animations for all people |

## Textures

The floor, wall, marble, tile and fabric textures in `Assets/MeetingRoom/Textures` were generated for this project. They have no third-party source.

## Software and models

| Software | Use | License |
| --- | --- | --- |
| Unity 6, XR Interaction Toolkit, OpenXR, glTFast | Engine and VR | Unity terms |
| Speaches, https://github.com/speaches-ai/speaches | Local speech server | MIT |
| Kokoro-82M (ONNX), https://huggingface.co/speaches-ai/Kokoro-82M-v1.0-ONNX | Voices of Kit, Jordan and Maya | Apache 2.0 |
| faster-distil-whisper-small.en, https://huggingface.co/Systran/faster-distil-whisper-small.en | Speech to text | MIT |
| Ollama, https://ollama.com | Local language model server | MIT |
| Gemma (gemma4:e2b) | Kit's live replies | Gemma Terms of Use |
| Blender | Trim and export of the office model | GPL |
