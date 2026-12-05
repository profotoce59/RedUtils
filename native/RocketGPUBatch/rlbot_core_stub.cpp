// Remplaçant de RLBot_Core_Interface.dll pour faire tourner des bots RLBotDotNet SANS le jeu.
//
// RLBotDotNet.Bot.GetFieldInfo() et GetBallPrediction() ne sont pas virtuelles : elles appellent
// directement cette DLL native ([DllImport("dll/RLBot_Core_Interface.dll")]). Le banc de duel
// redirige ce DllImport vers ce stub (NativeLibrary.SetDllImportResolver) — aucune modification
// du code des bots, donc les anciennes versions archivées tournent telles quelles.
//
// Contexte par THREAD : le banc appelle rlbot_stub_set_context() juste avant bot.GetOutput(), sur
// le thread qui exécute ce bot. Les pointeurs désignent de la mémoire gérée épinglée pendant
// l'appel ; RLBotDotNet recopie les octets (Marshal.Copy) avant d'appeler Free(), qui n'a donc
// rien à libérer.
//
// Signatures relevées par réflexion sur RLBotDotNet 2.0.0 (RLBotDotNet.Utils.RLBotInterface).
// ByteBufferStruct = { IntPtr ptr; int size; } — renvoyée par valeur, comme côté C#.

#include <stdint.h>

#ifdef _WIN32
	#define STUB_API extern "C" __declspec(dllexport)
#else
	#define STUB_API extern "C" __attribute__((visibility("default")))
#endif

struct ByteBufferStruct {
	const void* ptr;
	int32_t size;
};

namespace {
thread_local const void* t_field = nullptr;
thread_local int32_t t_fieldLen = 0;
thread_local const void* t_pred = nullptr;
thread_local int32_t t_predLen = 0;

ByteBufferStruct Empty() { return ByteBufferStruct{ nullptr, 0 }; }
}

// --- API propre au banc ---

STUB_API void rlbot_stub_set_context(const void* fieldInfo, int32_t fieldLen,
                                     const void* ballPrediction, int32_t predLen) {
	t_field = fieldInfo; t_fieldLen = fieldInfo ? fieldLen : 0;
	t_pred = ballPrediction; t_predLen = ballPrediction ? predLen : 0;
}

STUB_API void rlbot_stub_clear_context() {
	t_field = nullptr; t_fieldLen = 0;
	t_pred = nullptr; t_predLen = 0;
}

// --- Points d'entrée attendus par RLBotDotNet ---

// bool côté C# : marshallé en BOOL Win32 (4 octets).
STUB_API int32_t IsInitialized() { return 1; }

STUB_API ByteBufferStruct UpdateFieldInfoFlatbuffer() { return ByteBufferStruct{ t_field, t_fieldLen }; }
STUB_API ByteBufferStruct GetBallPrediction() { return ByteBufferStruct{ t_pred, t_predLen }; }

// Le banc fournit lui-même le paquet à GetOutput : ces voies ne sont jamais empruntées.
STUB_API ByteBufferStruct UpdateLiveDataPacketFlatbuffer() { return Empty(); }
STUB_API ByteBufferStruct FreshLiveDataPacketFlatbuffer(int32_t, int32_t) { return Empty(); }
STUB_API ByteBufferStruct UpdateRigidBodyTickFlatbuffer() { return Empty(); }
STUB_API ByteBufferStruct GetMatchSettings() { return Empty(); }
STUB_API ByteBufferStruct ReceiveChat(int32_t, int32_t, int32_t) { return Empty(); }

// Codes RLBotCoreStatus : 0 = Success. Rendu, quick chat et state setting sont ignorés : un bot
// qui fait du state setting en match faussera le duel, mais ne plantera pas.
STUB_API int32_t UpdatePlayerInputFlatbuffer(const void*, int32_t) { return 0; }
STUB_API int32_t SendQuickChat(const void*, int32_t) { return 0; }
STUB_API int32_t RenderGroup(const void*, int32_t) { return 0; }
STUB_API int32_t SetGameState(const void*, int32_t) { return 0; }

STUB_API void Free(void*) {}
