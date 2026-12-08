using System;
using System.Globalization;
using System.IO;
using System.Text;
using RedUtils;
using RedUtils.Math;

namespace Bot
{
	/// <summary>
	/// Mesure, en match, de la qualité des <b>placements</b> : les moments où la stratégie désigne au bot
	/// un point où se mettre (couverture, position de soutien, shadow, fin de rotation). Sert à voir si
	/// le bot y arrive et s'y tient, ou s'il le dépasse et tourne autour.
	///
	/// <para><b>Inerte par défaut.</b> Ne s'active que si la variable d'environnement
	/// <c>REDBOT_PLACEMENT_STATS</c> donne un dossier : on la pose pour un match RocketGPU
	/// (<c>tests/parking/placement-stats.ps1</c>), jamais en jeu. Chaque voiture écrit son propre
	/// fichier <c>.jsonl</c>, une ligne par épisode.</para>
	///
	/// <para><b>Épisode</b> : ticks consécutifs avec le même intent de placement et une cible qui ne
	/// saute pas de plus de <see cref="TargetJump"/> d'un tick à l'autre. Mesures :</para>
	/// <list type="bullet">
	/// <item><c>reached</c> : la voiture est passée à moins de <see cref="ZoneRadius"/> de la cible ;</item>
	/// <item><c>fastEntries</c> : entrées dans la zone à plus de <see cref="FastSpeed"/> — elle ne pourra
	/// pas s'y arrêter ;</item>
	/// <item><c>overshoots</c> : sorties de la zone jusqu'à plus de <see cref="OvershootRadius"/> alors que
	/// la cible a bougé de moins de <see cref="TargetStill"/> depuis l'entrée — la voiture a dépassé le
	/// point, ce n'est pas la cible qui est partie ;</item>
	/// <item><c>parkedTime</c> : temps dans la zone à moins de <see cref="ParkedSpeed"/> ;</item>
	/// <item><c>orbitTime</c> : temps hors de la zone après une première entrée, cible immobile depuis
	/// (même critère que les dépassements) — le temps passé à revenir ;</item>
	/// <item><c>parkedYawErrSum</c> : somme, sur les ticks garés, de l'écart de cap (deg) avec la direction
	/// voulue (vers la balle).</item>
	/// </list>
	/// </summary>
	internal sealed class PlacementStats
	{
		public const float ZoneRadius = 250f;
		public const float OvershootRadius = 500f;
		public const float FastSpeed = 1000f;
		public const float ParkedSpeed = 300f;
		public const float TargetStill = 300f;
		public const float TargetJump = 800f;
		/// <summary>Déplacement de la voiture en un tick au-delà duquel c'est une téléportation (but,
		/// engagement) : l'épisode est clos.</summary>
		private const float TeleportJump = 500f;

		private readonly string _path;
		private readonly StringBuilder _buffer = new();

		// Épisode en cours
		private string _intent;
		private Vec3 _lastTarget, _lastCarLoc;
		private float _start, _lastTime, _startDist, _minDist;
		private bool _inZone, _reached, _outAfterReach;
		private Vec3 _targetAtEntry;
		private int _fastEntries, _overshoots, _ticks, _parkedTicks;
		private float _parkedTime, _orbitTime, _parkedYawErrSum;

		private PlacementStats(string path) { _path = path; }

		/// <summary>Le traceur de cette voiture, ou null si la mesure n'est pas demandée.</summary>
		public static PlacementStats Create(string carName, int team, int index)
		{
			string dir = Environment.GetEnvironmentVariable("REDBOT_PLACEMENT_STATS");
			if (string.IsNullOrWhiteSpace(dir))
				return null;
			Directory.CreateDirectory(dir);
			string safe = carName.Replace(' ', '_').Replace('(', '_').Replace(')', '_');
			return new PlacementStats(Path.Combine(dir, $"{safe}_t{team}_i{index}_{Guid.NewGuid():N}.jsonl"));
		}

		/// <summary>
		/// Un tick. <paramref name="intent"/> null = pas de placement en cours ce tick.
		/// </summary>
		public void Update(float time, float dt, Car me, string intent, Vec3 target, Vec3 faceDir)
		{
			bool teleported = _intent != null && me.Location.Dist(_lastCarLoc) > TeleportJump;
			if (_intent != null && (intent != _intent || teleported || target.FlatDist(_lastTarget) > TargetJump))
				Close();

			_lastCarLoc = me.Location;
			if (intent == null)
				return;

			float dist = me.Location.FlatDist(target);
			float speed = me.Velocity.FlatLen();

			if (_intent == null)
			{
				_intent = intent;
				_start = time;
				_startDist = dist;
				_minDist = dist;
				_inZone = _reached = _outAfterReach = false;
				_fastEntries = _overshoots = _ticks = _parkedTicks = 0;
				_parkedTime = _orbitTime = _parkedYawErrSum = 0f;
			}

			_ticks++;
			_lastTime = time;
			_lastTarget = target;
			_minDist = MathF.Min(_minDist, dist);

			bool targetStill = _reached && target.FlatDist(_targetAtEntry) < TargetStill;

			if (!_inZone && dist < ZoneRadius)
			{
				_inZone = true;
				_reached = true;
				_outAfterReach = false;
				_targetAtEntry = target;
				if (speed > FastSpeed)
					_fastEntries++;
			}
			else if (_inZone && dist > ZoneRadius)
			{
				_inZone = false;
			}

			if (_reached && !_inZone && dist > OvershootRadius && !_outAfterReach && targetStill)
			{
				_overshoots++;
				_outAfterReach = true;
			}

			if (_inZone && speed < ParkedSpeed)
			{
				_parkedTime += dt;
				_parkedTicks++;
				if (faceDir.Length() > 0.5f)
					_parkedYawErrSum += me.Forward.FlatNorm().FlatAngle(faceDir.FlatNorm()) * 180f / MathF.PI;
			}
			else if (_reached && !_inZone && targetStill)
			{
				_orbitTime += dt;
			}
		}

		/// <summary>Clôt l'épisode en cours et l'écrit.</summary>
		private void Close()
		{
			if (_intent != null && _ticks > 1)
			{
				CultureInfo inv = CultureInfo.InvariantCulture;
				string F(float v) => v.ToString("0.###", inv);
				_buffer.Append("{\"intent\":\"").Append(_intent).Append('"')
					.Append(",\"start\":").Append(F(_start))
					.Append(",\"duration\":").Append(F(_lastTime - _start))
					.Append(",\"startDist\":").Append(F(_startDist))
					.Append(",\"minDist\":").Append(F(_minDist))
					.Append(",\"reached\":").Append(_reached ? "true" : "false")
					.Append(",\"fastEntries\":").Append(_fastEntries)
					.Append(",\"overshoots\":").Append(_overshoots)
					.Append(",\"parkedTime\":").Append(F(_parkedTime))
					.Append(",\"orbitTime\":").Append(F(_orbitTime))
					.Append(",\"parkedTicks\":").Append(_parkedTicks)
					.Append(",\"parkedYawErrSum\":").Append(F(_parkedYawErrSum))
					.Append("}\n");
				// Écrit tout de suite : le banc ne prévient pas le bot de la fin du match. Seul
				// l'épisode en cours au coup de sifflet final est perdu.
				File.AppendAllText(_path, _buffer.ToString());
				_buffer.Clear();
			}
			_intent = null;
		}
	}
}
