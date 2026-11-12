# MotionBricks ONNX model

SA Inbetween uses the SOMA float32 model `mmm_v6_soma_fp32.onnx`. The expected size is 757,864,273 bytes (about 723 MiB); the checksum is in [manifest.json](manifest.json) and matches `SA.Inbetween.Contract.ModelPins.SomaFp32OnnxSha256`.

The upstream file is in [NVlabs/motionbricks](https://github.com/NVlabs/motionbricks) at `motionbricks/assets/onnx/soma/mmm_v6_soma_fp32.onnx`.

In an SA Inbetween tools installation, the runtime layout is:

```text
SaInbetween/
  model/
    mmm_v6_soma_fp32.onnx
```

The existing CLI, baker, and other required support files remain part of that tools installation. This manifest identifies the model; it is not a complete tools distribution. Preserve the model notices described in `sa-inbetween/NOTICE` when preparing a distribution.

The model binary is excluded from this Git repository. On the original workstation, the local migration inventory records the verified file locations.
