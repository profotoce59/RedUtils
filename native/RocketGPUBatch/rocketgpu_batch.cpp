#include "rocketgpu_batch.h"

#include <rocketgpu/rocketgpu.h>
#include <rocketgpu/rocketsim_compat.h>

#include <algorithm>
#include <cstdio>
#include <cstdlib>
#include <exception>
#include <filesystem>
#include <memory>
#include <string>
#include <vector>

using namespace rocketgpu;
namespace rc = rocketgpu::compat;

static thread_local std::string g_lastError;

#define RGB_GUARD_BEGIN try { g_lastError.clear();
#define RGB_GUARD_END(retval) } catch (const std::exception& e) { \
		g_lastError = e.what(); std::fprintf(stderr, "[rocketgpu_batch] %s\n", e.what()); return retval; \
	} catch (...) { \
		g_lastError = "exception inconnue"; std::fprintf(stderr, "[rocketgpu_batch] exception inconnue\n"); return retval; \
	}

namespace {

struct Sim {
	std::unique_ptr<BatchSim> sim;
	int envs = 0;
	int carsPerEnv = 0;
	int padsPerEnv = 0;
	size_t carCap = 0;

	std::vector<CarState> cars;
	std::vector<BallState> balls;
	std::vector<EnvState> envStates;
	std::vector<BoostPadState> pads;
	std::vector<CarControls> controls;
	std::vector<EnvCommand> commands;
};

inline RGBVec3 ToRgb(const Vec3& v) { RGBVec3 r; r.x = v.x; r.y = v.y; r.z = v.z; return r; }
inline float Clamp1(float v) { return std::max(-1.0f, std::min(1.0f, v)); }

} // namespace

RGB_API int32_t rgb_backend(void) {
#if defined(ROCKETGPU_USE_CUDA)
	return 1;
#else
	return 0;
#endif
}

RGB_API const char* rgb_last_error(void) { return g_lastError.c_str(); }

RGB_API int32_t rgb_set_mesh_dir(const char* dir) {
	RGB_GUARD_BEGIN
		if (!dir || !std::filesystem::is_directory(std::filesystem::path(dir) / "soccar")) {
			g_lastError = std::string("pas de dossier soccar/ dans ") + (dir ? dir : "(null)");
			return -1;
		}
		// _putenv_s et non SetEnvironmentVariable : RocketGPU lit l'environnement de la CRT.
#ifdef _WIN32
		_putenv_s("ROCKETGPU_COLLISION_MESH_DIR", dir);
#else
		setenv("ROCKETGPU_COLLISION_MESH_DIR", dir, 1);
#endif
		return 0;
	RGB_GUARD_END(-1)
}

RGB_API void* rgb_create(int32_t envCount, int32_t carsPerEnv, const int32_t* teams, uint64_t seed) {
	RGB_GUARD_BEGIN
		if (envCount <= 0 || carsPerEnv <= 0 || carsPerEnv > 8 || !teams) {
			g_lastError = "paramètres invalides";
			return nullptr;
		}
		auto s = std::make_unique<Sim>();

		SimConfig cfg;
		cfg.env_count = envCount;
		cfg.max_cars_per_env = carsPerEnv;
		cfg.tick_dt = 1.0f / 120.0f;
		cfg.mode = Mode::Soccar;
		cfg.enable_boost_pads = 1;
		cfg.enable_car_car_collisions = 1;
		cfg.enable_demos = 1;
		cfg.enable_scoring = 1;
		cfg.respawn_rng_seed = seed;
		s->sim = std::make_unique<BatchSim>(cfg);

		s->envs = envCount;
		s->carsPerEnv = carsPerEnv;
		s->carCap = s->sim->car_capacity();
		const size_t logical = static_cast<size_t>(envCount) * static_cast<size_t>(carsPerEnv);
		if (s->carCap < logical) {
			g_lastError = "car_capacity inférieure à envCount * carsPerEnv";
			return nullptr;
		}
		s->padsPerEnv = static_cast<int>(s->sim->boost_pad_capacity() / static_cast<size_t>(envCount));

		std::vector<int32_t> counts(static_cast<size_t>(envCount), carsPerEnv);
		s->sim->set_env_car_count(counts.data(), counts.size());

		std::vector<Team> t(s->carCap, Team::Blue);
		for (size_t i = 0; i < logical; ++i)
			t[i] = teams[i % static_cast<size_t>(carsPerEnv)] ? Team::Orange : Team::Blue;
		s->sim->set_teams(t.data(), t.size());

		std::vector<CarConfig> configs(s->carCap, OctaneConfig());
		s->sim->set_car_configs(configs.data(), configs.size());

		s->sim->reset_to_kickoff(seed);

		s->cars.resize(s->carCap);
		s->balls.resize(static_cast<size_t>(envCount));
		s->envStates.resize(static_cast<size_t>(envCount));
		s->pads.resize(s->sim->boost_pad_capacity());
		s->controls.assign(s->carCap, CarControls{});
		s->commands.assign(static_cast<size_t>(envCount), EnvCommand{});
		return s.release();
	RGB_GUARD_END(nullptr)
}

RGB_API void rgb_destroy(void* sim) {
	RGB_GUARD_BEGIN
		delete (Sim*)sim;
	RGB_GUARD_END()
}

RGB_API int32_t rgb_env_count(void* sim) { return sim ? ((Sim*)sim)->envs : 0; }
RGB_API int32_t rgb_pads_per_env(void* sim) { return sim ? ((Sim*)sim)->padsPerEnv : 0; }

RGB_API int32_t rgb_pad_layout(void* sim, RGBVec3* pos, int32_t* isBig, int32_t count) {
	RGB_GUARD_BEGIN
		if (!sim || !pos || !isBig) return -1;
		// La disposition par défaut EST l'arène officielle (rocketgpu.h : « A default ArenaLayout is
		// the official arena ») : mêmes pads, même ordre que les états de BatchSim. Le banc vérifie
		// cet ordre en comparant les drapeaux is_big à ceux des états téléchargés.
		const ArenaLayout layout;
		const int n = std::min<int>(count, static_cast<int>(layout.boost_pads.size()));
		for (int i = 0; i < n; ++i) {
			pos[i] = ToRgb(layout.boost_pads[static_cast<size_t>(i)].pos);
			isBig[i] = layout.boost_pads[static_cast<size_t>(i)].is_big ? 1 : 0;
		}
		return n;
	RGB_GUARD_END(-1)
}

RGB_API int32_t rgb_reset_kickoff(void* sim, const int32_t* mask, int32_t countdownTicks,
                                  int32_t keepPads, int32_t resetScore, const uint64_t* seeds) {
	RGB_GUARD_BEGIN
		Sim* s = (Sim*)sim;
		if (!s || !mask) return -1;
		bool any = false;
		for (int e = 0; e < s->envs; ++e) {
			EnvCommand c{};
			if (mask[e]) {
				any = true;
				c.reset_to_kickoff = 1;
				c.reset_scoreboard = resetScore ? 1 : 0;
				c.reset_tick_count = resetScore ? 1 : 0;
				c.keep_boost_pads = keepPads ? 1 : 0;
				c.kickoff_countdown_ticks = static_cast<uint16_t>(std::max(0, std::min(countdownTicks, 60000)));
				c.kickoff_seed = seeds ? seeds[e] : 0;
			}
			s->commands[static_cast<size_t>(e)] = c;
		}
		if (any)
			s->sim->apply_env_commands(s->commands.data(), s->commands.size());
		return 0;
	RGB_GUARD_END(-1)
}

RGB_API int32_t rgb_set_controls(void* sim, const RGBControls* controls, int32_t count) {
	RGB_GUARD_BEGIN
		Sim* s = (Sim*)sim;
		if (!s || !controls) return -1;
		const size_t n = std::min(static_cast<size_t>(count), s->carCap);
		for (size_t i = 0; i < n; ++i) {
			const RGBControls& c = controls[i];
			CarControls& d = s->controls[i];
			d.throttle  = Clamp1(c.throttle);
			d.steer     = Clamp1(c.steer);
			d.pitch     = Clamp1(c.pitch);
			d.yaw       = Clamp1(c.yaw);
			d.roll      = Clamp1(c.roll);
			d.jump      = c.jump      ? 1 : 0;
			d.boost     = c.boost     ? 1 : 0;
			d.handbrake = c.handbrake ? 1 : 0;
		}
		s->sim->upload_controls(s->controls.data(), s->controls.size());
		return 0;
	RGB_GUARD_END(-1)
}

RGB_API int32_t rgb_step(void* sim, int32_t ticks) {
	RGB_GUARD_BEGIN
		Sim* s = (Sim*)sim;
		if (!s || ticks <= 0) return -1;
		s->sim->step(ticks);
		return 0;
	RGB_GUARD_END(-1)
}

RGB_API int32_t rgb_get_state(void* sim, RGBCar* cars, RGBBall* balls, RGBEnv* envs, RGBPad* pads) {
	RGB_GUARD_BEGIN
		Sim* s = (Sim*)sim;
		if (!s) return -1;

		if (cars) {
			s->sim->download_car_states(s->cars.data(), s->cars.size());
			const size_t logical = static_cast<size_t>(s->envs) * static_cast<size_t>(s->carsPerEnv);
			for (size_t i = 0; i < logical; ++i) {
				const CarState& c = s->cars[i];
				const rc::RotMat m = rc::PublicRotMatFromCarState(c);
				RGBCar& o = cars[i];
				o.pos = ToRgb(c.pos);
				o.vel = ToRgb(c.vel);
				o.angVel = ToRgb(c.ang_vel);
				o.forward = ToRgb(m.forward);
				o.right = ToRgb(m.right);
				o.up = ToRgb(m.up);
				o.boost = c.boost;
				o.isOnGround = c.is_on_ground;
				o.hasJumped = c.has_jumped;
				o.hasDoubleJumped = c.has_double_jumped;
				o.isSupersonic = c.is_supersonic;
				o.isDemoed = c.is_demoed;
				o.drivingDisabled = c.driving_disabled;
				o.latestTouchTick = c.latest_touch_tick;
				o.touchLocation = ToRgb(c.latest_touch_location);
				o.touchNormal = ToRgb(c.latest_touch_normal);
			}
		}
		if (balls) {
			s->sim->download_ball_states(s->balls.data(), s->balls.size());
			for (size_t e = 0; e < s->balls.size(); ++e) {
				const BallState& b = s->balls[e];
				balls[e].pos = ToRgb(b.pos);
				balls[e].vel = ToRgb(b.vel);
				balls[e].angVel = ToRgb(b.ang_vel);
			}
		}
		if (envs) {
			s->sim->download_env_states(s->envStates.data(), s->envStates.size());
			for (size_t e = 0; e < s->envStates.size(); ++e) {
				const EnvState& v = s->envStates[e];
				envs[e].tick = v.tick;
				envs[e].blueScore = v.blue_score;
				envs[e].orangeScore = v.orange_score;
				envs[e].lastScoredTeam = v.last_scored_team;
				envs[e].goalScoredThisTick = v.goal_scored_this_tick;
			}
		}
		if (pads) {
			s->sim->download_boost_pad_states(s->pads.data(), s->pads.size());
			for (size_t i = 0; i < s->pads.size(); ++i) {
				pads[i].isActive = s->pads[i].is_active;
				pads[i].cooldown = s->pads[i].cooldown;
				pads[i].isBig = s->pads[i].is_big;
			}
		}
		return 0;
	RGB_GUARD_END(-1)
}
