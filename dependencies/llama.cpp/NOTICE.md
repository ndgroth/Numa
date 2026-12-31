# Bundled llama.cpp for Windows x64

Numa uses the server and libraries from [llama.cpp release b13792](https://github.com/ggml-org/llama.cpp/releases/tag/b13792) with CUDA 12.4. The GGML authors' [MIT license](LICENSE-llama.cpp) and the [LLVM OpenMP notice](win-x64/0-LICENSE-LLVM-OpenMP) accompany the runtime. The CUDA Runtime and cuBLAS libraries are NVIDIA components covered by the [NVIDIA CUDA 12.4 SDK license](https://docs.nvidia.com/cuda/archive/12.4.1/eula/index.html).

| Upstream Windows archive | SHA-256 |
|---|---|
| llama-b13792-bin-win-cuda-12.4-x64.zip | b15bb98c252458713926d0a3dc3140d71592e9c751b5cc6bba17423a2ca49a26 |
| cudart-llama-bin-win-cuda-12.4-x64.zip | 8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6 |

Run `git lfs pull` after cloning. The manager checks the pinned inventory and the SHA-256 of every runtime file before launching. Update the inventory, its pin, and these release references together when upgrading. The GGUF library and its own licenses remain in the external Numa data directory.
