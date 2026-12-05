cmake_minimum_required(VERSION 3.21)
project("RocketGPUBatch" LANGUAGES CXX)

# Natif du banc de duel (Duel/) :
#   - RocketGPUBatch : N matchs dans un seul rocketgpu::BatchSim (CUDA par défaut, CPU possible) ;
#   - RLBotCoreStub  : remplaçant de RLBot_Core_Interface.dll (aucune dépendance).
#
#   cmake -S . -B build-cuda -G "Visual Studio 17 2022" -A x64 -T cuda=<racine CUDA 12.8+>
#   cmake -S . -B build-cpu  -A x64 -DRGB_CUDA=OFF
# (native/build-native.ps1 fait tout ça.)

option(RGB_CUDA "Construire RocketGPUBatch avec les noyaux CUDA" ON)

set(ROCKETGPU_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../../../refs/RocketGPU" CACHE PATH
    "Racine du dépôt RocketGPU (https://github.com/thecosmicskye/RocketGPU)")

if(NOT EXISTS "${ROCKETGPU_DIR}/include/rocketgpu/rocketgpu.h")
    message(FATAL_ERROR "RocketGPU introuvable dans ${ROCKETGPU_DIR}. "
                        "Lancer native/build-native.ps1, ou passer -DROCKETGPU_DIR=<chemin du clone>.")
endif()

# --- Stub RLBot : construit dans tous les cas, ne dépend de rien ---
add_library(RLBotCoreStub SHARED rlbot_core_stub.cpp)
set_target_properties(RLBotCoreStub PROPERTIES CXX_STANDARD 17 OUTPUT_NAME "RLBotCoreStub")

# --- RocketGPU ---
if(RGB_CUDA)
    # CUDA doit être activé ICI, au niveau le plus haut qui lie du code CUDA (règle de
    # enable_language) — donc avant add_subdirectory. Et l'architecture doit être fixée avant
    # enable_language : sinon CMake met sa valeur par défaut et la détection de RocketGPU
    # (nvidia-smi) est sautée. RTX 50xx = 120, qui exige CUDA 12.8+.
    if(NOT DEFINED CMAKE_CUDA_ARCHITECTURES)
        find_program(RGB_NVIDIA_SMI nvidia-smi)
        if(RGB_NVIDIA_SMI)
            execute_process(COMMAND ${RGB_NVIDIA_SMI} --query-gpu=compute_cap --format=csv,noheader,nounits
                            OUTPUT_VARIABLE _caps OUTPUT_STRIP_TRAILING_WHITESPACE ERROR_QUIET)
            string(REGEX MATCH "[0-9]+\\.[0-9]+" _cap "${_caps}")
            if(_cap)
                string(REPLACE "." "" _arch "${_cap}")
                set(CMAKE_CUDA_ARCHITECTURES "${_arch}" CACHE STRING "Architecture CUDA" FORCE)
            endif()
        endif()
    endif()
    message(STATUS "RocketGPUBatch : CUDA, architecture ${CMAKE_CUDA_ARCHITECTURES}")
    enable_language(CUDA)
    set(ROCKETGPU_USE_CUDA ON CACHE BOOL "" FORCE)
else()
    message(STATUS "RocketGPUBatch : CPU")
    set(ROCKETGPU_USE_CUDA OFF CACHE BOOL "" FORCE)
endif()
set(ROCKETGPU_BUILD_PYTHON OFF CACHE BOOL "" FORCE)
set(ROCKETGPU_BUILD_BENCH OFF CACHE BOOL "" FORCE)

add_subdirectory("${ROCKETGPU_DIR}" "${CMAKE_CURRENT_BINARY_DIR}/rocketgpu")

add_library(RocketGPUBatch SHARED rocketgpu_batch.cpp rocketgpu_batch.h)
set_target_properties(RocketGPUBatch PROPERTIES
    CXX_STANDARD 17
    CXX_STANDARD_REQUIRED ON
    OUTPUT_NAME "RocketGPUBatch"
    POSITION_INDEPENDENT_CODE ON)
target_link_libraries(RocketGPUBatch PRIVATE rocketgpu)

if(MSVC)
    target_compile_options(RocketGPUBatch PRIVATE /utf-8)
    target_compile_options(RLBotCoreStub PRIVATE /utf-8)
endif()
