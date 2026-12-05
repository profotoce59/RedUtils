cmake_minimum_required(VERSION 3.21)
project("RocketGPUC" LANGUAGES CXX)

# Façade du BOT (recherche de frappe). Toujours le build CPU de RocketGPU : le bot simule une
# seule arène à la fois, cas où CUDA n'apporte que de la latence (transferts hôte <-> GPU à chaque
# lecture d'état). CUDA sert au banc de duel : voir ../RocketGPUBatch.

# Clone de RocketGPU. Par défaut : HardcodeBot/refs/RocketGPU. Surchargeable : -DROCKETGPU_DIR=...
set(ROCKETGPU_DIR "${CMAKE_CURRENT_SOURCE_DIR}/../../../refs/RocketGPU" CACHE PATH
    "Racine du dépôt RocketGPU (https://github.com/thecosmicskye/RocketGPU)")

if(NOT EXISTS "${ROCKETGPU_DIR}/include/rocketgpu/rocketgpu.h")
    message(FATAL_ERROR "RocketGPU introuvable dans ${ROCKETGPU_DIR}. "
                        "Lancer native/build-native.ps1, ou passer -DROCKETGPU_DIR=<chemin du clone>.")
endif()

# Options de RocketGPU, imposées avant add_subdirectory.
set(ROCKETGPU_USE_CUDA OFF CACHE BOOL "" FORCE)
set(ROCKETGPU_BUILD_PYTHON OFF CACHE BOOL "" FORCE)
set(ROCKETGPU_BUILD_BENCH OFF CACHE BOOL "" FORCE)
# Binaire portable : la DLL est recopiée à côté de Bot.exe et peut changer de machine.
set(ROCKETGPU_NATIVE_ARCH OFF CACHE BOOL "" FORCE)

add_subdirectory("${ROCKETGPU_DIR}" "${CMAKE_CURRENT_BINARY_DIR}/rocketgpu")

add_library(RocketGPUC SHARED rocketgpu_c.cpp rocketgpu_c.h)

set_target_properties(RocketGPUC PROPERTIES
    CXX_STANDARD 17
    CXX_STANDARD_REQUIRED ON
    # Nom attendu par le DllImport côté C# (RocketGPUC.dll / libRocketGPUC.so)
    OUTPUT_NAME "RocketGPUC"
    POSITION_INDEPENDENT_CODE ON)

target_link_libraries(RocketGPUC PRIVATE rocketgpu)

if(MSVC)
    target_compile_options(RocketGPUC PRIVATE /utf-8)
endif()
