#include "rocketgpu_c.h"

#include <rocketgpu/rocketgpu.h>
#include <rocketgpu/rocketsim_compat.h>

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <exception>
#include <filesystem>
#include <memory>
#include <mutex>
#include <string>

namespace rc = rocketgpu::compat;
using rocketgpu::Vec3;

// Aucune exception ne doit traverser la frontière P/Invoke : le CLR ne sait pas dérouler une
// exception C++ et le processus mourrait sans message exploitable.
#define RSC_GUARD_BEGIN try {
#define RSC_GUARD_END(retval) } catch (const std::exception& e) { \
		std::fprintf(stderr, "[rocketgpu_c] %s\n", e.what()); return retval; \
	} catch (...) { \
		std::fprintf(stderr, "[rocketgpu_c] exception inconnue\n"); return retval; \
	}

static inline Vec3 ToVec(const RSVec3& v) { return Vec3(v.x, v.y, v.z); }
static inline RSVec3 FromVec(const Vec3& v) { RSVec3 r; r.x = v.x; r.y = v.y; r.z = v.z; return r; }
static inline float Clamp1(float v) { return std::max(-1.0f, std::min(1.0f, v)); }

// ---------------------------------------------------------------- init

static std::mutex g_initMutex;
static bool g_initialized = false;
// Arène témoin, jamais détruite : garde vivant le cache de géométrie de RocketGPU (weak_ptr dans
// rocketgpu.cpp). Sans elle, la dernière arène détruite libérerait les meshes et la suivante les
// rechargerait depuis le disque.
static rc::Arena* g_keepAlive = nullptr;

static void SetMeshEnv(const std::string& dir) {
	// getenv() côté RocketGPU lit l'environnement de la CRT : Environment.SetEnvironmentVariable
	// (Win32) ne le met PAS à jour après le démarrage du processus. D'où _putenv_s ici, dans la
	// même CRT que RocketGPU (lien statique dans cette DLL).
#ifdef _WIN32
	_putenv_s("ROCKETGPU_COLLISION_MESH_DIR", dir.c_str());
#else
	setenv("ROCKETGPU_COLLISION_MESH_DIR", dir.c_str(), 1);
#endif
}

RSC_API int32_t rsc_init(const char* collisionMeshesFolder) {
	RSC_GUARD_BEGIN
		std::lock_guard<std::mutex> lock(g_initMutex);
		if (g_initialized)
			return 0;
		if (!collisionMeshesFolder || !*collisionMeshesFolder) {
			std::fprintf(stderr, "[rocketgpu_c] dossier de meshes vide\n");
			return -1;
		}
		std::filesystem::path dir(collisionMeshesFolder);
		if (!std::filesystem::is_directory(dir / "soccar")) {
			std::fprintf(stderr, "[rocketgpu_c] %s ne contient pas de dossier soccar/\n", collisionMeshesFolder);
			return -1;
		}
		SetMeshEnv(dir.string());
		g_keepAlive = rc::Arena::Create(rc::GameMode::SOCCAR, rc::ArenaConfig{}, 120.0f);
		g_initialized = g_keepAlive != nullptr;
		return g_initialized ? 0 : -1;
	RSC_GUARD_END(-1)
}

RSC_API int32_t rsc_is_initialized(void) {
	std::lock_guard<std::mutex> lock(g_initMutex);
	return g_initialized ? 1 : 0;
}

// ---------------------------------------------------------------- arène

RSC_API void* rsc_arena_create(float tickRate) {
	RSC_GUARD_BEGIN
		if (!rsc_is_initialized()) return nullptr;
		return rc::Arena::Create(rc::GameMode::SOCCAR, rc::ArenaConfig{}, tickRate);
	RSC_GUARD_END(nullptr)
}

RSC_API void* rsc_arena_clone(void* arena) {
	RSC_GUARD_BEGIN
		if (!arena) return nullptr;
		return ((rc::Arena*)arena)->Clone(false);
	RSC_GUARD_END(nullptr)
}

RSC_API void rsc_arena_destroy(void* arena) {
	RSC_GUARD_BEGIN
		delete (rc::Arena*)arena;
	RSC_GUARD_END()
}

RSC_API void rsc_arena_step(void* arena, int32_t ticks) {
	RSC_GUARD_BEGIN
		if (arena && ticks > 0)
			((rc::Arena*)arena)->Step(ticks);
	RSC_GUARD_END()
}

RSC_API uint64_t rsc_arena_tick_count(void* arena) {
	return arena ? ((rc::Arena*)arena)->GetTickCount() : 0;
}

// ---------------------------------------------------------------- voitures

RSC_API uint32_t rsc_arena_add_car(void* arena, int32_t team) {
	RSC_GUARD_BEGIN
		if (!arena) return 0;
		rc::Car* car = ((rc::Arena*)arena)->AddCar(team == 0 ? rocketgpu::Team::Blue : rocketgpu::Team::Orange,
		                                          rocketgpu::OctaneConfig());
		return car ? car->id : 0;
	RSC_GUARD_END(0)
}

RSC_API int32_t rsc_car_set_state(void* arena, uint32_t carId, const RSCarState* s) {
	RSC_GUARD_BEGIN
		if (!arena || !s) return -1;
		rc::Car* car = ((rc::Arena*)arena)->GetCar(carId);
		if (!car) return -1;

		rc::CarStateCompat st = car->GetState();

		st.pos    = ToVec(s->pos);
		st.vel    = ToVec(s->vel);
		st.angVel = ToVec(s->angVel);
		st.rotMat.forward = ToVec(s->forward);
		st.rotMat.right   = ToVec(s->right);
		st.rotMat.up      = ToVec(s->up);

		st.isOnGround = s->isOnGround != 0;
		// Les roues suivent l'état au sol : un état posé hérite sinon du contact des roues du
		// candidat précédent, lu par la force d'adhérence et l'auto-roll au premier tick.
		for (bool& w : st.wheelsWithContact) w = st.isOnGround;
		st.hasJumped        = s->hasJumped       != 0;
		st.hasDoubleJumped  = s->hasDoubleJumped != 0;
		st.hasFlipped       = s->hasFlipped      != 0;
		st.isJumping        = s->isJumping       != 0;
		st.isFlipping       = s->isFlipping      != 0;
		// RocketGPU reconstruit ses horloges internes depuis jumpTime, qu'il attend multiple exact
		// du tick (v3 : jump_ticks / 120).
		const float tick = ((rc::Arena*)arena)->GetTickTime();
		st.jumpTime         = std::round(s->jumpTime / tick) * tick;
		st.flipTime         = s->flipTime;
		st.airTimeSinceJump = s->airTimeSinceJump;
		// airTime n'est pas dans RSCarState : on le déduit plutôt que d'hériter de celui du
		// candidat précédent (l'arène est réutilisée). Exact pour les deux amorçages du bot :
		// au sol (0) et au décollage (temps depuis le début du saut).
		st.airTime          = st.isOnGround ? 0.0f : (st.isJumping ? st.jumpTime : s->airTimeSinceJump);
		st.flipRelTorque    = ToVec(s->flipRelTorque);

		st.boost            = s->boost;
		st.isBoosting       = s->isBoosting != 0;
		st.boostingTime     = s->boostingTime;
		st.timeSinceBoosted = s->timeSinceBoosted;
		st.supersonicTime   = s->supersonicTime;
		const float speed2 = s->vel.x * s->vel.x + s->vel.y * s->vel.y + s->vel.z * s->vel.z;
		st.isSupersonic     = speed2 >= 2200.0f * 2200.0f;

		st.handbrakeVal     = s->handbrakeVal;
		st.isDemoed         = s->isDemoed != 0;
		st.demoRespawnTimer = s->demoRespawnTimer;

		// Obligatoire avec RocketGPU : sans ça, le pas suivant ne reconstruit pas ses horloges.
		st.tickCountSinceUpdate = 0;

		car->SetState(st);
		return 0;
	RSC_GUARD_END(-1)
}

RSC_API int32_t rsc_car_get_state(void* arena, uint32_t carId, RSCarState* out) {
	RSC_GUARD_BEGIN
		if (!arena || !out) return -1;
		rc::Car* car = ((rc::Arena*)arena)->GetCar(carId);
		if (!car) return -1;

		const rc::CarStateCompat st = car->GetState();

		out->pos     = FromVec(st.pos);
		out->vel     = FromVec(st.vel);
		out->angVel  = FromVec(st.angVel);
		out->forward = FromVec(st.rotMat.forward);
		out->right   = FromVec(st.rotMat.right);
		out->up      = FromVec(st.rotMat.up);

		out->isOnGround       = st.isOnGround;
		out->hasJumped        = st.hasJumped;
		out->hasDoubleJumped  = st.hasDoubleJumped;
		out->hasFlipped       = st.hasFlipped;
		out->isJumping        = st.isJumping;
		out->isFlipping       = st.isFlipping;
		out->jumpTime         = st.jumpTime;
		out->flipTime         = st.flipTime;
		out->airTimeSinceJump = st.airTimeSinceJump;
		out->flipRelTorque    = FromVec(st.flipRelTorque);

		out->boost            = st.boost;
		out->isBoosting       = st.isBoosting;
		out->boostingTime     = st.boostingTime;
		out->timeSinceBoosted = st.timeSinceBoosted;
		out->supersonicTime   = st.supersonicTime;

		out->handbrakeVal     = st.handbrakeVal;
		out->isDemoed         = st.isDemoed;
		out->demoRespawnTimer = st.demoRespawnTimer;

		out->ballHitValid = st.ballHitInfo.isValid;
		out->ballHitTick  = st.ballHitInfo.tickCountWhenHit;
		return 0;
	RSC_GUARD_END(-1)
}

RSC_API int32_t rsc_car_set_controls(void* arena, uint32_t carId, const RSCarControls* c) {
	RSC_GUARD_BEGIN
		if (!arena || !c) return -1;
		rc::Car* car = ((rc::Arena*)arena)->GetCar(carId);
		if (!car) return -1;

		rocketgpu::CarControls ctrl;
		ctrl.throttle  = Clamp1(c->throttle);
		ctrl.steer     = Clamp1(c->steer);
		ctrl.pitch     = Clamp1(c->pitch);
		ctrl.yaw       = Clamp1(c->yaw);
		ctrl.roll      = Clamp1(c->roll);
		ctrl.jump      = c->jump      != 0;
		ctrl.boost     = c->boost     != 0;
		ctrl.handbrake = c->handbrake != 0;

		car->SetControls(ctrl);
		return 0;
	RSC_GUARD_END(-1)
}

// ---------------------------------------------------------------- balle

RSC_API void rsc_ball_set_state(void* arena, const RSBallState* s) {
	RSC_GUARD_BEGIN
		if (!arena || !s) return;
		rc::Ball* ball = ((rc::Arena*)arena)->ball;
		rc::BallStateCompat st = ball->GetState();
		st.pos    = ToVec(s->pos);
		st.vel    = ToVec(s->vel);
		st.angVel = ToVec(s->angVel);
		st.tickCountSinceUpdate = 0;
		ball->SetState(st);
	RSC_GUARD_END()
}

RSC_API void rsc_ball_get_state(void* arena, RSBallState* out) {
	RSC_GUARD_BEGIN
		if (!arena || !out) return;
		const rc::BallStateCompat st = ((rc::Arena*)arena)->ball->GetState();
		out->pos    = FromVec(st.pos);
		out->vel    = FromVec(st.vel);
		out->angVel = FromVec(st.angVel);
	RSC_GUARD_END()
}
