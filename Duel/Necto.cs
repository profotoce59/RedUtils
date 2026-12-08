using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Duel
{
	/// <summary>
	/// Necto (RLBotPack, bot RLGym) comme adversaire du banc, sans RLBot.
	///
	/// <para><b>Partage du travail.</b> Le banc reproduit en C# tout ce que fait <c>bot.py</c> autour du
	/// réseau : décodage façon <c>rlgym_compat</c>, observation de <c>necto_obs.py</c>, cadence d'une
	/// décision tous les 8 ticks, engagement codé en dur. Seul le réseau (TorchScript) tourne dans un
	/// processus Python (<c>Duel/necto/necto_server.py</c>), appelé une fois par tick du banc avec toutes
	/// les observations en attente de tous les matchs.</para>
	///
	/// <para><b>Écart connu avec RLBot.</b> L'engagement codé en dur ne démarre qu'à la fin du compte à
	/// rebours (<c>IsRoundActive</c>). Le banc annonce <c>IsKickoffPause</c> dès le début du compte à
	/// rebours ; pris tel quel, l'index d'engagement de Necto défilerait pendant que la voiture est
	/// bloquée et la séquence (1,4 s) serait finie avant le départ.</para>
	/// </summary>
	public sealed class NectoCar
	{
		public const int TickSkip = 8;
		private const int Pads = 34;

		public readonly int Index, Team;
		private readonly int _n;

		// --- bot.py ---
		private int _ticks = TickSkip;          // initialize_agent : action dès le premier tick
		private bool _updateAction = true;
		private readonly double[] _action = new double[8];
		private readonly double[] _controls = new double[8];
		private int _kickoffIndex = -1;
		private double _prevTime;
		private int _ticksElapsed;

		// --- rlgym_compat.GameState ---
		private readonly double[] _onGroundTicks;

		// --- necto_obs.NectoObsBuilder ---
		private readonly double[] _demoTimers;
		private double[] _boostTimers;

		// --- requête en cours (phase A -> phase B) ---
		public float[] PendingObs;
		public bool Prepared;
		private bool _kickoffPause;
		private float _ballY;
		private readonly float[] _posX, _posY;
		private readonly int[] _teams;

		public NectoCar(int index, int team, int carCount, int[] teams)
		{
			Index = index; Team = team; _n = carCount; _teams = teams;
			_onGroundTicks = new double[carCount];
			_demoTimers = new double[carCount];
			_posX = new float[carCount];
			_posY = new float[carCount];
		}

		public static int ObsLength(int carCount)
		{
			int l = 1 + carCount + Pads;
			return 32 + l * 24 + l;
		}

		/// <summary>
		/// Phase A (thread du match) : début de <c>get_output</c>, jusqu'à la construction de l'observation.
		/// </summary>
		public void Prepare(ReadOnlySpan<RGBCar> cars, in RGBBall ball, ReadOnlySpan<RGBPad> padsRlbot,
			RGBVec3[] padPos, bool[] padBig, float now, bool kickoffPause)
		{
			double delta = now - _prevTime;
			_prevTime = now;
			_ticksElapsed = (int)Math.Round(delta * 120.0, MidpointRounding.ToEven);
			_ticks += _ticksElapsed;

			for (int i = 0; i < _n; i++)
			{
				if (cars[i].IsOnGround != 0) _onGroundTicks[i] = 0;
				else _onGroundTicks[i] += _ticksElapsed;
				_posX[i] = cars[i].Pos.X;
				_posY[i] = cars[i].Pos.Y;
			}
			_ballY = ball.Pos.Y;
			_kickoffPause = kickoffPause;

			double[] prevAction = Dump != null ? (double[])_action.Clone() : null;
			PendingObs = null;
			if (_updateAction)
			{
				_updateAction = false;
				PendingObs = BuildObs(cars, ball, padsRlbot, padPos, padBig);
			}
			Prepared = true;

			if (Dump != null) WriteDump(cars, ball, padsRlbot, padPos, padBig, prevAction);
		}

		// ------------------------------------------------------------------ contrôle du portage

		/// <summary>
		/// Vidage tick par tick (état brut façon paquet RLBot + observation construite) pour la voiture
		/// choisie par <c>DUEL_NECTO_DUMP</c>. <c>Duel/necto/check_obs.py</c> le rejoue dans le vrai
		/// <c>necto_obs.py</c> + <c>rlgym_compat</c> et compare.
		/// </summary>
		public StreamWriter Dump;
		public int DumpTicksLeft;

		private void WriteDump(ReadOnlySpan<RGBCar> cars, in RGBBall ball, ReadOnlySpan<RGBPad> pads,
			RGBVec3[] padPos, bool[] padBig, double[] prevAction)
		{
			var inv = System.Globalization.CultureInfo.InvariantCulture;
			string V(in RGBVec3 v) => string.Format(inv, "[{0:R},{1:R},{2:R}]", v.X, v.Y, v.Z);
			var sb = new StringBuilder();
			sb.Append("{\"index\":").Append(Index).Append(",\"team\":").Append(Team)
				.Append(",\"ticksElapsed\":").Append(_ticksElapsed)
				.Append(",\"ball\":{\"pos\":").Append(V(ball.Pos)).Append(",\"vel\":").Append(V(ball.Vel))
				.Append(",\"angVel\":").Append(V(ball.AngVel)).Append("},\"cars\":[");
			for (int i = 0; i < _n; i++)
			{
				ref readonly RGBCar c = ref cars[i];
				var (p, y, r) = Packets.ToEuler(c.Forward, c.Right, c.Up);
				if (i > 0) sb.Append(',');
				sb.Append("{\"team\":").Append(_teams[i])
					.Append(",\"pos\":").Append(V(c.Pos)).Append(",\"vel\":").Append(V(c.Vel))
					.Append(",\"angVel\":").Append(V(c.AngVel))
					.Append(",\"rot\":[").Append(p.ToString("R", inv)).Append(',').Append(y.ToString("R", inv)).Append(',').Append(r.ToString("R", inv)).Append(']')
					.Append(",\"wheel\":").Append(c.IsOnGround != 0 ? "true" : "false")
					.Append(",\"doubleJumped\":").Append(c.HasDoubleJumped != 0 ? "true" : "false")
					.Append(",\"demolished\":").Append(c.IsDemoed != 0 ? "true" : "false")
					.Append(",\"boost\":").Append((int)MathF.Round(c.Boost)).Append('}');
			}
			sb.Append("],\"pads\":[");
			for (int k = 0; k < pads.Length; k++) sb.Append(k > 0 ? "," : "").Append(pads[k].IsActive != 0 ? 1 : 0);
			sb.Append("],\"padPos\":[");
			for (int k = 0; k < padPos.Length; k++) sb.Append(k > 0 ? "," : "").Append(V(padPos[k]));
			sb.Append("],\"padBig\":[");
			for (int k = 0; k < padBig.Length; k++) sb.Append(k > 0 ? "," : "").Append(padBig[k] ? "true" : "false");
			sb.Append("],\"prevAction\":[");
			for (int k = 0; k < 8; k++) sb.Append(k > 0 ? "," : "").Append(prevAction[k].ToString("R", inv));
			sb.Append("],\"obs\":");
			if (PendingObs == null) sb.Append("null");
			else
			{
				sb.Append('[');
				for (int k = 0; k < PendingObs.Length; k++) sb.Append(k > 0 ? "," : "").Append(PendingObs[k].ToString("R", inv));
				sb.Append(']');
			}
			sb.Append('}');
			Dump.WriteLine(sb.ToString());
			if (--DumpTicksLeft <= 0) { Dump.Dispose(); Dump = null; }
		}

		/// <summary>
		/// Phase B (après le réseau) : fin de <c>get_output</c>. <paramref name="result"/> = action du réseau
		/// si une observation était en attente.
		/// </summary>
		public RGBControls Finish(float[] result)
		{
			Prepared = false;
			if (result != null)
				for (int k = 0; k < 8; k++) _action[k] = result[k];

			if (_ticks >= TickSkip)
			{
				_ticks = 0;
				Array.Copy(_action, _controls, 8);
				_updateAction = true;
			}

			MaybeDoKickoff();

			return new RGBControls
			{
				Throttle = (float)_controls[0], Steer = (float)_controls[1], Pitch = (float)_controls[2],
				Yaw = (float)_controls[3], Roll = (float)_controls[4],
				Jump = _controls[5] > 0 ? 1 : 0, Boost = _controls[6] > 0 ? 1 : 0, Handbrake = _controls[7] > 0 ? 1 : 0,
			};
		}

		// ------------------------------------------------------------------ engagement (bot.py)

		private static readonly double[][] Kickoff = BuildKickoff();

		private static double[][] BuildKickoff()
		{
			// throttle, steer, pitch, yaw, roll, jump, boost, handbrake
			var seq = new List<double[]>();
			void Add(int frames, double[] a) { for (int i = 0; i < frames * 4; i++) seq.Add(a); }
			Add(11, new double[] { 1, 0, 0, 0, 0, 0, 1, 0 });
			Add(4, new double[] { 1, -1, 0, 0, 0, 0, 1, 0 });
			Add(2, new double[] { 1, 0, 0, 0, 0, 1, 1, 0 });
			Add(1, new double[] { 1, 0, 0, 0, 0, 0, 1, 0 });
			Add(1, new double[] { 1, 0, -0.7, 0.8, 0, 1, 1, 0 });
			Add(13, new double[] { 1, 0, 1, 0, 0, 0, 1, 0 });
			Add(10, new double[] { 1, 0, 0.5, 0, 1, 0, 0, 0 });
			return seq.ToArray();
		}

		public int KickoffsTaken;

		private void MaybeDoKickoff()
		{
			if (_kickoffPause)
			{
				if (_kickoffIndex >= 0)
				{
					_kickoffIndex += _ticksElapsed;
				}
				else if (_kickoffIndex == -1)
				{
					bool taker = false;
					var d = new double[_n];
					double min = double.MaxValue;
					for (int i = 0; i < _n; i++)
					{
						d[i] = Math.Sqrt((double)_posX[i] * _posX[i] + (double)_posY[i] * _posY[i]);
						min = Math.Min(min, d[i]);
					}
					if (Math.Abs(min - d[Index]) <= 10)
					{
						taker = true;
						for (int i = 0; i < _n; i++)
						{
							if (Math.Abs(d[i] - d[Index]) <= 10 && _teams[i] == Team && i != Index)
							{
								bool isLeft = Team == 0 ? _posX[i] < _posX[Index] : _posX[i] > _posX[Index];
								if (!isLeft) taker = false;   // celui de gauche y va
							}
						}
					}
					_kickoffIndex = taker ? 0 : -2;
					if (taker) KickoffsTaken++;
				}

				if (_kickoffIndex >= 0 && _kickoffIndex < Kickoff.Length && _ballY == 0f)
				{
					Array.Copy(Kickoff[_kickoffIndex], _action, 8);
					Array.Copy(_action, _controls, 8);
				}
			}
			else
			{
				_kickoffIndex = -1;
			}
		}

		// ------------------------------------------------------------------ observation (necto_obs.py)

		private static readonly double[] Norm = BuildNorm();

		private static double[] BuildNorm()
		{
			var n = new double[24];
			for (int c = 0; c < 24; c++) n[c] = 1;
			for (int c = 5; c < 11; c++) n[c] = 2300;
			for (int c = 17; c < 20; c++) n[c] = 5.5;
			return n;
		}

		private float[] BuildObs(ReadOnlySpan<RGBCar> cars, in RGBBall ball, ReadOnlySpan<RGBPad> pads,
			RGBVec3[] padPos, bool[] padBig)
		{
			int l = 1 + _n + Pads;
			var qkv = new double[l, 24];

			// balle
			qkv[0, 3] = 1;
			Put(qkv, 0, 5, ball.Pos); Put(qkv, 0, 8, ball.Vel); Put(qkv, 0, 17, ball.AngVel);

			// joueurs : moi, mes coéquipiers, puis les adversaires (ordre des index)
			var order = new List<int> { Index };
			for (int i = 0; i < _n; i++) if (i != Index && _teams[i] == Team) order.Add(i);
			for (int i = 0; i < _n; i++) if (_teams[i] != Team) order.Add(i);

			int r = 1;
			foreach (int i in order)
			{
				ref readonly RGBCar c = ref cars[i];
				if (_teams[i] == 0) qkv[r, 1] = 1; else qkv[r, 2] = 1;
				Put(qkv, r, 5, c.Pos); Put(qkv, r, 8, c.Vel);
				Put(qkv, r, 11, c.Forward); Put(qkv, r, 14, c.Up);
				Put(qkv, r, 17, c.AngVel);
				qkv[r, 20] = MathF.Round(c.Boost) / 100.0;   // boost entier, arrondi comme Packets.BuildPacket
				qkv[r, 22] = (c.IsOnGround != 0 || _onGroundTicks[i] <= 6) ? 1 : 0;
				qkv[r, 23] = c.HasDoubleJumped != 0 ? 0 : 1;
				// « Different than training » : minuterie qui boucle 3 -> 0 à chaque observation.
				if (_demoTimers[i] <= 0) _demoTimers[i] = 3;
				else _demoTimers[i] = Math.Max(_demoTimers[i] - TickSkip / 120.0, 0);
				qkv[r, 21] = _demoTimers[i] / 10;
				r++;
			}

			// pads (ordre RLBot ; z de RLBot : 73 gros, 70 petits)
			_boostTimers ??= new double[Pads];
			for (int k = 0; k < Pads; k++)
			{
				int row = 1 + _n + k;
				double z = padBig[k] ? 73.0 : 70.0;
				qkv[row, 4] = 1;
				qkv[row, 5] = padPos[k].X; qkv[row, 6] = padPos[k].Y; qkv[row, 7] = z;
				qkv[row, 20] = 0.12 + 0.88 * (padBig[k] ? 1 : 0);

				double active = pads[k].IsActive != 0 ? 1 : 0;
				if (active == 1 && _boostTimers[k] == 0) _boostTimers[k] = 0.4 + 0.6 * (z > 72 ? 1 : 0);
				_boostTimers[k] *= active;
				qkv[row, 21] = _boostTimers[k];
				_boostTimers[k] -= TickSkip / 1200.0;
				if (_boostTimers[k] < 0) _boostTimers[k] = 0;
			}

			for (int i = 0; i < l; i++)
				for (int c = 0; c < 24; c++) qkv[i, c] /= Norm[c];

			// build_obs
			const int main = 1;
			qkv[main, 0] = 1;
			if (Team == 1)
			{
				for (int i = 0; i < l; i++)
				{
					(qkv[i, 1], qkv[i, 2]) = (qkv[i, 2], qkv[i, 1]);
					for (int c = 5; c < 20; c++)
						if ((c - 5) % 3 != 2) qkv[i, c] = -qkv[i, c];
				}
			}

			var obs = new float[32 + l * 24 + l];
			var q = new double[32];
			for (int c = 0; c < 24; c++) q[c] = qkv[main, c];
			for (int c = 0; c < 8; c++) q[24 + c] = _action[c];
			for (int c = 0; c < 32; c++) obs[c] = (float)q[c];

			for (int i = 0; i < l; i++)
			{
				for (int c = 0; c < 24; c++)
				{
					double v = qkv[i, c];
					if (c >= 5 && c < 11) v -= q[c];
					obs[32 + i * 24 + c] = (float)v;
				}
			}
			// masque : tout à 0 (la tranche de necto_obs.py est vide)
			return obs;
		}

		private static void Put(double[,] a, int row, int col, in RGBVec3 v)
		{
			a[row, col] = v.X; a[row, col + 1] = v.Y; a[row, col + 2] = v.Z;
		}
	}

	/// <summary>Les voitures Necto d'un match.</summary>
	public sealed class NectoSide
	{
		public readonly NectoCar[] Cars;
		public readonly int[] CarIndices;

		public NectoSide(int[] carIndices, int team, int carCount, int[] teams)
		{
			CarIndices = carIndices;
			Cars = new NectoCar[carIndices.Length];
			for (int k = 0; k < carIndices.Length; k++)
				Cars[k] = new NectoCar(carIndices[k], team, carCount, teams);

			// DUEL_NECTO_DUMP=<fichier> : vidage de la 1re voiture Necto du 1er match créé (contrôle du portage).
			string dump = Environment.GetEnvironmentVariable("DUEL_NECTO_DUMP");
			if (!string.IsNullOrWhiteSpace(dump) && System.Threading.Interlocked.Exchange(ref _dumpTaken, 1) == 0)
			{
				Cars[0].Dump = new StreamWriter(dump) { AutoFlush = true };
				Cars[0].DumpTicksLeft = 6000;
			}
		}

		private static int _dumpTaken;

		public void Prepare(ReadOnlySpan<RGBCar> cars, in RGBBall ball, ReadOnlySpan<RGBPad> padsRlbot,
			RGBVec3[] padPos, bool[] padBig, float now, bool kickoffPause)
		{
			foreach (NectoCar c in Cars) c.Prepare(cars, ball, padsRlbot, padPos, padBig, now, kickoffPause);
		}

		public int KickoffsTaken
		{
			get { int s = 0; foreach (NectoCar c in Cars) s += c.KickoffsTaken; return s; }
		}
	}

	/// <summary>
	/// Processus Python du réseau de Necto. Un appel par tick du banc, avec les observations de toutes
	/// les voitures Necto qui décident ce tick-ci (une sur huit en moyenne).
	/// </summary>
	public sealed class NectoBridge : IDisposable
	{
		private readonly Process _proc;
		private readonly Stream _toPy, _fromPy;
		private readonly StreamWriter _log;
		private readonly int _carCount, _l;
		private byte[] _sendBuf = Array.Empty<byte>();
		private byte[] _recvBuf = Array.Empty<byte>();

		public long Calls, Inferences;
		public double Seconds;

		private readonly List<NectoCar> _batch = new();

		public NectoBridge(string python, string server, string model, int carCount, string logPath)
		{
			_carCount = carCount;
			_l = 1 + carCount + 34;
			var psi = new ProcessStartInfo(python)
			{
				UseShellExecute = false,
				RedirectStandardInput = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				CreateNoWindow = true,
			};
			psi.ArgumentList.Add("-I");
			psi.ArgumentList.Add(server);
			psi.ArgumentList.Add(model);
			_proc = Process.Start(psi) ?? throw new InvalidOperationException($"impossible de lancer {python}");
			_log = new StreamWriter(logPath) { AutoFlush = true };
			_proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (_log) _log.WriteLine(e.Data); };
			_proc.BeginErrorReadLine();
			_toPy = _proc.StandardInput.BaseStream;
			_fromPy = _proc.StandardOutput.BaseStream;

			var hello = new byte[4];
			ReadExact(hello, 4);
			if (Encoding.ASCII.GetString(hello) != "NECT")
				throw new InvalidOperationException("serveur Necto : poignée de main inattendue.");
		}

		/// <summary>Phase B pour tous les matchs : réseau sur les observations en attente, puis fin de
		/// get_output de chaque voiture Necto, commandes écrites dans <paramref name="controls"/>.</summary>
		public void Step(Match[] slots, RGBControls[] controls, int n)
		{
			_batch.Clear();
			foreach (Match m in slots)
			{
				if (m?.Necto == null) continue;
				foreach (NectoCar c in m.Necto.Cars)
					if (c.Prepared && c.PendingObs != null) _batch.Add(c);
			}

			float[][] results = null;
			if (_batch.Count > 0)
			{
				long t0 = Stopwatch.GetTimestamp();
				results = Infer(_batch);
				Seconds += (Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency;
				Calls++;
				Inferences += _batch.Count;
			}

			for (int e = 0; e < slots.Length; e++)
			{
				Match m = slots[e];
				if (m?.Necto == null) continue;
				foreach (NectoCar c in m.Necto.Cars)
				{
					if (!c.Prepared) continue;
					float[] r = null;
					if (c.PendingObs != null) r = results[_batch.IndexOf(c)];
					controls[e * n + c.Index] = c.Finish(r);
					c.PendingObs = null;
				}
			}
		}

		private float[][] Infer(List<NectoCar> batch)
		{
			int per = 32 + _l * 24 + _l;
			int bytes = 8 + batch.Count * per * 4;
			if (_sendBuf.Length < bytes) _sendBuf = new byte[bytes];
			BitConverter.TryWriteBytes(new Span<byte>(_sendBuf, 0, 4), batch.Count);
			BitConverter.TryWriteBytes(new Span<byte>(_sendBuf, 4, 4), _l);
			for (int b = 0; b < batch.Count; b++)
			{
				float[] obs = batch[b].PendingObs;
				if (obs.Length != per) throw new InvalidOperationException("observation Necto de taille inattendue.");
				Buffer.BlockCopy(obs, 0, _sendBuf, 8 + b * per * 4, per * 4);
			}
			_toPy.Write(_sendBuf, 0, bytes);
			_toPy.Flush();

			int want = batch.Count * 8 * 4;
			if (_recvBuf.Length < want) _recvBuf = new byte[want];
			ReadExact(_recvBuf, want);
			var res = new float[batch.Count][];
			for (int b = 0; b < batch.Count; b++)
			{
				res[b] = new float[8];
				Buffer.BlockCopy(_recvBuf, b * 32, res[b], 0, 32);
			}
			return res;
		}

		private void ReadExact(byte[] buf, int count)
		{
			int got = 0;
			while (got < count)
			{
				int r = _fromPy.Read(buf, got, count - got);
				if (r <= 0)
					throw new InvalidOperationException("serveur Necto arrêté (voir necto.log).");
				got += r;
			}
		}

		public void Dispose()
		{
			try
			{
				var end = new byte[8];
				_toPy.Write(end, 0, 8);
				_toPy.Flush();
				if (!_proc.WaitForExit(5000)) _proc.Kill();
			}
			catch { try { _proc.Kill(); } catch { } }
			_proc.Dispose();
			_log.Dispose();
		}
	}
}
