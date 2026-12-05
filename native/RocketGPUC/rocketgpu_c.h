// Façade C plate au-dessus de RocketGPU (C++, build CPU), destinée au P/Invoke depuis C#.
//
// Remplace RocketSimC. L'API (préfixe rsc_, structures RSCarState/RSBallState/RSCarControls) est
// gardée À L'IDENTIQUE, octet pour octet : RedUtils/Interop/RocketSimNative.cs n'a changé que de
// nom de bibliothèque et de fonction d'initialisation.
//
// POURQUOI RocketGPU ET PAS RocketSim :
//   - exactitude : RocketGPU reproduit le jeu au bit près sur 13,9 M de ticks enregistrés
//     (RocketSim v3 : 4,3 % de ticks exacts, erreur moyenne 1,63 à 120 ticks). Une recherche de
//     frappe qui juge des contacts au tick près en profite directement ;
//   - vrais meshes : RocketGPU charge la géométrie complète (coins, rampes, buts). Le mode
//     « plans seulement » de RocketSimC (balle qui traverse les coins sans signal) disparaît.
//
// CE QUE CE N'EST PAS : un gain de vitesse massif pour UNE arène. Le débit de RocketGPU vient du
// traitement par lots (des milliers d'arènes pas à pas ensemble, CPU ou CUDA). Ici le bot déroule
// ses candidats un par un dans une seule arène : compter un ordre de grandeur comparable à RocketSim.
// Le banc de duel (Duel/), lui, exploite le traitement par lots — voir native/RocketGPUBatch.
//
// Mêmes règles de marshalling que l'ancienne façade : uniquement float/int32/uint64, pas de bool,
// pas de Vec aligné sur 16 octets côté C#. La rotation passe en vecteurs de base forward/right/up
// (convention RocketSim, la même que RedUtils Mat3x3).

#ifndef ROCKETGPU_C_H
#define ROCKETGPU_C_H

#include <stdint.h>

#ifdef _WIN32
	#define RSC_API __declspec(dllexport)
#else
	#define RSC_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct { float x, y, z; } RSVec3;

typedef struct {
	RSVec3 pos, vel, angVel;
	RSVec3 forward, right, up;   // RotMat, en vecteurs de base

	int32_t isOnGround;
	int32_t hasJumped, hasDoubleJumped, hasFlipped;
	int32_t isJumping, isFlipping;
	// Conventions RocketSim v3 (celles de RocketGPU) :
	//   jumpTime         : temps depuis le DÉBUT du saut tant que isJumping, depuis sa FIN ensuite.
	//                      Arrondi au tick par rsc_car_set_state (RocketGPU l'exige multiple de tick).
	//   airTimeSinceJump : temps en l'air depuis la FIN du saut (0 au sol ou sans saut).
	float   jumpTime, flipTime, airTimeSinceJump;
	RSVec3  flipRelTorque;

	float   boost;
	int32_t isBoosting;
	float   boostingTime, timeSinceBoosted, supersonicTime;

	float   handbrakeVal;
	int32_t isDemoed;
	float   demoRespawnTimer;

	// Lecture seule : renseignés par rsc_car_get_state, ignorés par rsc_car_set_state.
	int32_t  ballHitValid;
	uint64_t ballHitTick;
} RSCarState;

typedef struct { RSVec3 pos, vel, angVel; } RSBallState;

typedef struct {
	float   throttle, steer, pitch, yaw, roll;
	int32_t jump, boost, handbrake;
} RSCarControls;

// --- Initialisation globale (une fois par processus, thread-safe) ---
// collisionMeshesFolder : dossier contenant soccar/*.cmf (RLArenaCollisionDumper — les mêmes que
// ceux de rlgym/rocketsim). Positionne ROCKETGPU_COLLISION_MESH_DIR pour le processus, puis crée
// une arène témoin gardée en vie : elle valide les meshes tout de suite et garde le cache de
// géométrie chaud (sans elle, chaque création d'arène rechargerait les meshes).
// Retour : 0 = ok, -1 = échec (message sur stderr).
RSC_API int32_t rsc_init(const char* collisionMeshesFolder);

RSC_API int32_t rsc_is_initialized(void);

// --- Arène (Soccar uniquement) ---
RSC_API void*    rsc_arena_create(float tickRate);
RSC_API void*    rsc_arena_clone(void* arena);
RSC_API void     rsc_arena_destroy(void* arena);
RSC_API void     rsc_arena_step(void* arena, int32_t ticks);
RSC_API uint64_t rsc_arena_tick_count(void* arena);

// --- Voitures (Octane) ---
// Retourne l'id de la voiture créée, ou 0 en cas d'échec.
RSC_API uint32_t rsc_arena_add_car(void* arena, int32_t team);
RSC_API int32_t  rsc_car_set_state(void* arena, uint32_t carId, const RSCarState* state);
RSC_API int32_t  rsc_car_get_state(void* arena, uint32_t carId, RSCarState* out);
RSC_API int32_t  rsc_car_set_controls(void* arena, uint32_t carId, const RSCarControls* controls);

// --- Balle ---
RSC_API void rsc_ball_set_state(void* arena, const RSBallState* state);
RSC_API void rsc_ball_get_state(void* arena, RSBallState* out);

#ifdef __cplusplus
}
#endif

#endif // ROCKETGPU_C_H
