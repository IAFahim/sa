---
license: other
license_name: nvidia-open-model-agreement
license_link: https://www.nvidia.com/en-us/agreements/enterprise-software/nvidia-open-model-agreement/
tags:
- onnx
- motion-generation
- animation
- soma
- motionbricks
---

# MotionBricks SOMA FP32 ONNX

An unchanged copy of NVIDIA's `mmm_v6_soma_fp32.onnx`, prepared for use with SA Inbetween and other compatible MotionBricks runtimes.

The model was developed by NVIDIA Corporation & Affiliates. This is a community distribution of the upstream export. Its bytes match the original Git LFS object in [NVlabs/motionbricks](https://github.com/NVlabs/motionbricks/tree/54fc563aeaaf819a753d72cc9fdc6713989cdd43/motionbricks/assets/onnx/soma). Original model information is available in [NVIDIA's model card](https://huggingface.co/nvidia/MotionBricks) and the [SOMA model documentation](https://github.com/NVlabs/motionbricks/blob/54fc563aeaaf819a753d72cc9fdc6713989cdd43/docs/soma_model.md).

## Model file

| Property | Value |
| --- | --- |
| File | `mmm_v6_soma_fp32.onnx` |
| Precision | FP32 |
| Size | 757,864,273 bytes (about 723 MiB) |
| SHA-256 | `856419dc72aeb14e591eebf4dd0ea05734a2506ddb00bcd39dd6dac2ad60f4fb` |
| Upstream revision | `54fc563aeaaf819a753d72cc9fdc6713989cdd43` |

`soma_n1.json` is the unchanged upstream configuration. It describes the model's tensor names, shapes, joint names, sample rate and token limits. Its optional FP16 variant is a separate upstream artifact.

## Use

The network generates skeletal-motion features conditioned on recent and target poses. A compatible runtime must encode the input poses and decode the generated features. SA Inbetween supplies that integration for character-animation workflows.

For an SA Inbetween tools installation, place the ONNX file at `SaInbetween/model/mmm_v6_soma_fp32.onnx`. Install the generator, baker, character-family file and a properly licensed rest pose separately according to the tools documentation.

Use the accompanying `SHA256SUMS` and `provenance.json` to verify a download. Keep the licence and notices with any redistributed copy.

## Licence and attribution

Licensed by NVIDIA Corporation under the NVIDIA Open Model Agreement.

The full agreement is included in [LICENSE.pdf](LICENSE.pdf); its source is the [official NVIDIA licence page](https://www.nvidia.com/en-us/agreements/enterprise-software/nvidia-open-model-agreement/). The original upstream licence identification is preserved in [UPSTREAM_LICENSE.md](UPSTREAM_LICENSE.md), and attribution is recorded in [NOTICE](NOTICE).

The agreement permits distribution of the unchanged Work subject to its terms, including supplying the licence. The model retains NVIDIA's licence when used with separately licensed application code.

## Scope and limitations

This package contains the FP32 model, its configuration, and redistribution metadata. Training data, example motions and local evaluation pose libraries have separate terms and are distributed separately from this model package.

The upstream documentation describes the model's training data, intended uses and limitations. Compatibility and motion quality depend on the consuming runtime's pose encoding and decoding. File-integrity checks establish that this artifact is unchanged; they do not establish new inference-performance or motion-quality results.
