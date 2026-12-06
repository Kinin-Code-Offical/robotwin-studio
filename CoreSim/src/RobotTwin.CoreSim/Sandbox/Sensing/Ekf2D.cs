using System;

namespace RobotTwin.CoreSim.Sandbox.Sensing
{
    /// <summary>
    /// [fuzyon-ekf] A planar extended Kalman filter for a ground vehicle: state [x, y, θ, v, b_ω, b_a] (east, north, heading,
    /// forward speed, gyro bias, accelerometer bias). The IMU's yaw rate and forward acceleration drive the prediction; a
    /// GPS fix corrects x and y, a speed (odometry) corrects v, a heading (a compass, the IMU's own attitude) corrects θ.
    /// The biases walk slowly. The covariance's position part says how far the estimate may be off.
    /// </summary>
    public sealed class Ekf2D
    {
        public const int N = 6;
        public readonly double[] X = new double[N];
        public readonly double[,] P = new double[N, N];

        /// <summary>Noise densities: gyro (rad/s), accelerometer (m/s²), bias walks (per √s).</summary>
        public double GyroNoise { get; set; } = 0.01;
        public double AccelNoise { get; set; } = 0.1;
        public double GyroBiasWalk { get; set; } = 1e-4;
        public double AccelBiasWalk { get; set; } = 1e-3;

        public Ekf2D(double x, double y, double heading, double positionSigma = 1, double headingSigma = 0.1)
        {
            X[0] = x;
            X[1] = y;
            X[2] = heading;
            P[0, 0] = P[1, 1] = positionSigma * positionSigma;
            P[2, 2] = headingSigma * headingSigma;
            P[3, 3] = 1;
            P[4, 4] = 0.01 * 0.01;
            P[5, 5] = 0.1 * 0.1;
        }

        public double PositionSigma => Math.Sqrt(Math.Max(0, P[0, 0] + P[1, 1]));

        public void Predict(double gyroZ, double accelX, double dt)
        {
            double th = X[2], v = X[3];
            double w = gyroZ - X[4], a = accelX - X[5];
            double c = Math.Cos(th), s = Math.Sin(th);
            X[0] += v * c * dt;
            X[1] += v * s * dt;
            X[2] = Wrap(th + w * dt);
            X[3] += a * dt;
            var F = Identity();
            F[0, 2] = -v * s * dt;
            F[0, 3] = c * dt;
            F[1, 2] = v * c * dt;
            F[1, 3] = s * dt;
            F[2, 4] = -dt;
            F[3, 5] = -dt;
            var Q = new double[N, N];
            Q[2, 2] = GyroNoise * GyroNoise * dt;
            Q[3, 3] = AccelNoise * AccelNoise * dt;
            Q[4, 4] = GyroBiasWalk * GyroBiasWalk * dt;
            Q[5, 5] = AccelBiasWalk * AccelBiasWalk * dt;
            var FP = Mul(F, P);
            var FPFt = MulT(FP, F);
            for (int i = 0; i < N; i++)
                for (int j = 0; j < N; j++) P[i, j] = FPFt[i, j] + Q[i, j];
        }

        /// <summary>A GPS fix (east, north) with its standard deviation; returns the innovation's length.</summary>
        public double UpdatePosition(double x, double y, double sigma)
        {
            var H = new double[2, N];
            H[0, 0] = 1;
            H[1, 1] = 1;
            var z = new[] { x - X[0], y - X[1] };
            Update(H, z, new[] { sigma * sigma, sigma * sigma });
            return Math.Sqrt(z[0] * z[0] + z[1] * z[1]);
        }

        public void UpdateSpeed(double v, double sigma)
        {
            var H = new double[1, N];
            H[0, 3] = 1;
            Update(H, new[] { v - X[3] }, new[] { sigma * sigma });
        }

        public void UpdateHeading(double heading, double sigma)
        {
            var H = new double[1, N];
            H[0, 2] = 1;
            Update(H, new[] { Wrap(heading - X[2]) }, new[] { sigma * sigma });
        }

        private void Update(double[,] H, double[] innovation, double[] r)
        {
            int m = innovation.Length;
            var PHt = new double[N, m];
            for (int i = 0; i < N; i++)
                for (int k = 0; k < m; k++)
                    for (int j = 0; j < N; j++) PHt[i, k] += P[i, j] * H[k, j];
            var S = new double[m, m];
            for (int a = 0; a < m; a++)
            {
                for (int b = 0; b < m; b++)
                    for (int j = 0; j < N; j++) S[a, b] += H[a, j] * PHt[j, b];
                S[a, a] += r[a];
            }

            var Si = m == 1 ? new[,] { { 1 / S[0, 0] } } : Inverse2(S);
            var K = new double[N, m];
            for (int i = 0; i < N; i++)
                for (int k = 0; k < m; k++)
                    for (int b = 0; b < m; b++) K[i, k] += PHt[i, b] * Si[b, k];
            for (int i = 0; i < N; i++)
                for (int k = 0; k < m; k++) X[i] += K[i, k] * innovation[k];
            X[2] = Wrap(X[2]);
            var KH = new double[N, N];
            for (int i = 0; i < N; i++)
                for (int j = 0; j < N; j++)
                    for (int k = 0; k < m; k++) KH[i, j] += K[i, k] * H[k, j];
            var I_KH = Identity();
            for (int i = 0; i < N; i++)
                for (int j = 0; j < N; j++) I_KH[i, j] -= KH[i, j];
            var np = Mul(I_KH, P);
            for (int i = 0; i < N; i++)
                for (int j = 0; j < N; j++) P[i, j] = 0.5 * (np[i, j] + np[j, i]);
        }

        private static double[,] Inverse2(double[,] s)
        {
            double det = s[0, 0] * s[1, 1] - s[0, 1] * s[1, 0];
            return new[,] { { s[1, 1] / det, -s[0, 1] / det }, { -s[1, 0] / det, s[0, 0] / det } };
        }

        private static double[,] Identity()
        {
            var m = new double[N, N];
            for (int i = 0; i < N; i++) m[i, i] = 1;
            return m;
        }

        private static double[,] Mul(double[,] a, double[,] b)
        {
            var r = new double[N, N];
            for (int i = 0; i < N; i++)
                for (int k = 0; k < N; k++)
                {
                    double v = a[i, k];
                    if (v == 0) continue;
                    for (int j = 0; j < N; j++) r[i, j] += v * b[k, j];
                }

            return r;
        }

        private static double[,] MulT(double[,] a, double[,] b)
        {
            var r = new double[N, N];
            for (int i = 0; i < N; i++)
                for (int j = 0; j < N; j++)
                {
                    double s = 0;
                    for (int k = 0; k < N; k++) s += a[i, k] * b[j, k];
                    r[i, j] = s;
                }

            return r;
        }

        public static double Wrap(double a)
        {
            while (a > Math.PI) a -= 2 * Math.PI;
            while (a < -Math.PI) a += 2 * Math.PI;
            return a;
        }
    }
}
