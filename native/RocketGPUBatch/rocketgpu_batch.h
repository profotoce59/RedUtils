// Façade C du banc de duel (Duel/) au-dessus de rocketgpu::BatchSim : N matchs indépendants
// avancés pas à pas ENSEMBLE, sur GPU (build CUDA) ou CPU. Les deux builds exposent exactement la
// même API ; seul rgb_backend() les distingue.
//
// Disposition : env e, voiture k -> indice e * carsPerEnv + k dans tous les tableaux de voitures.
// Les équipes sont fixées par emplacement à la création (teams[k], identique pour chaque env).
//
// Toutes les fonctions sont thread-unsafe vis-à-vis d'une même instance : le banc les appelle
// depuis un seul thread, entre deux vagues de calcul des bots.

#ifndef ROCKETGPU_BATCH_H
#define ROCKETGPU_BATCH_H

#include <stdint.h>

#ifdef _WIN32
	#define RGB_API __declspec(dllexport)
#else
	#define RGB_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct { float x, y, z; } RGBVec3;

typedef struct {
	RGBVec3 pos, vel, angVel;
	RGBVec3 forward, right, up;      // convention RocketSim (= RedUtils Mat3x3)
	float   boost;                   // 0..100
	int32_t isOnGround;              // RLBot has_wheel_contact
	int32_t hasJumped, hasDoubleJumped;
	int32_t isSupersonic;            // RLBot : |vel| >= 2200
	int32_t isDemoed;
	int32_t drivingDisabled;         // ticks restants de compte à rebours (voiture bloquée)
	uint64_t latestTouchTick;        // ~0 tant que la voiture n'a jamais touché la balle
	RGBVec3 touchLocation, touchNormal;
} RGBCar;

typedef struct { RGBVec3 pos, vel, angVel; } RGBBall;

typedef struct {
	uint32_t tick;
	uint32_t blueScore, orangeScore;
	int32_t  lastScoredTeam;         // -1 : aucun
	int32_t  goalScoredThisTick;
} RGBEnv;

typedef struct {
	int32_t isActive;
	float   cooldown;                // secondes avant réapparition
	int32_t isBig;
} RGBPad;

typedef struct {
	float   throttle, steer, pitch, yaw, roll;
	int32_t jump, boost, handbrake;
} RGBControls;

// 1 = build CUDA, 0 = build CPU.
RGB_API int32_t rgb_backend(void);

// Dossier contenant soccar/*.cmf. À appeler avant rgb_create. 0 = ok.
RGB_API int32_t rgb_set_mesh_dir(const char* dir);

// Dernier message d'erreur du thread appelant ("" si aucun).
RGB_API const char* rgb_last_error(void);

// teams : carsPerEnv entiers (0 bleu, 1 orange). Voitures Octane. Renvoie NULL en cas d'échec.
RGB_API void* rgb_create(int32_t envCount, int32_t carsPerEnv, const int32_t* teams, uint64_t seed);
RGB_API void  rgb_destroy(void* sim);

RGB_API int32_t rgb_env_count(void* sim);
RGB_API int32_t rgb_pads_per_env(void* sim);

// Positions des pads de boost dans l'ordre des états renvoyés par rgb_get_state (l'ordre
// interne de RocketGPU, PAS celui de RLBot : le banc les retrie). count = rgb_pads_per_env.
RGB_API int32_t rgb_pad_layout(void* sim, RGBVec3* pos, int32_t* isBig, int32_t count);

// Engagement pour les envs dont mask[e] != 0. countdownTicks : voitures bloquées ce nombre de
// ticks (compte à rebours du jeu ; 0 = départ immédiat). keepPads : garder pads et minuteries
// (comme le jeu après un but). resetScore : remettre le tableau d'affichage à zéro (début de
// match). seeds : graine du tirage des positions d'engagement par env (0 = tirage neuf), ou NULL.
RGB_API int32_t rgb_reset_kickoff(void* sim, const int32_t* mask, int32_t countdownTicks,
                                  int32_t keepPads, int32_t resetScore, const uint64_t* seeds);

// count = envCount * carsPerEnv.
RGB_API int32_t rgb_set_controls(void* sim, const RGBControls* controls, int32_t count);
RGB_API int32_t rgb_step(void* sim, int32_t ticks);

// Télécharge l'état de toutes les envs (un seul aller-retour GPU). Chaque pointeur peut être NULL.
// Tailles : cars = envCount*carsPerEnv, balls/envs = envCount, pads = envCount*padsPerEnv.
RGB_API int32_t rgb_get_state(void* sim, RGBCar* cars, RGBBall* balls, RGBEnv* envs, RGBPad* pads);

#ifdef __cplusplus
}
#endif

#endif // ROCKETGPU_BATCH_H
