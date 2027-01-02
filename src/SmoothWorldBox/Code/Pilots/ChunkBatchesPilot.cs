using System;
using SmoothWorldBox.Core;

namespace SmoothWorldBox.Pilots
{
    public static class ChunkBatchesPilot
    {
        private static bool _captured;
        private static bool _origChunkBatches;
        private static int _origDebugBatchSize = 128;

        public static void CaptureDefaults()
        {
            if (_captured)
            {
                return;
            }

            try
            {
                _origChunkBatches = DebugConfig.isOn(DebugOption.ChunkBatches);
                _origDebugBatchSize = ParallelHelper.DEBUG_BATCH_SIZE;
                _captured = true;
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyChunkBatches, ex);
            }
        }

        public static void Sync()
        {
            if (!_captured)
            {
                return;
            }

            try
            {
                bool active = FeatureCircuitBreaker.IsRunnableFast(
                    FeatureCircuitBreaker.SlotChunkBatches,
                    ModSettings.EffectiveChunkBatches);

                bool desiredFlag = active ? true : _origChunkBatches;
                int desiredSize = active ? ModSettings.ChunkBatchSize : _origDebugBatchSize;

                if (DebugConfig.isOn(DebugOption.ChunkBatches) != desiredFlag)
                {
                    DebugConfig.setOption(DebugOption.ChunkBatches, desiredFlag);
                }

                if (ParallelHelper.DEBUG_BATCH_SIZE != desiredSize)
                {
                    ParallelHelper.DEBUG_BATCH_SIZE = desiredSize;
                }
            }
            catch (Exception ex)
            {
                FeatureCircuitBreaker.Trip(FeatureCircuitBreaker.KeyChunkBatches, ex);
            }
        }

        public static void RestoreDefaults()
        {
            if (!_captured)
            {
                return;
            }

            try
            {
                DebugConfig.setOption(DebugOption.ChunkBatches, _origChunkBatches);
                ParallelHelper.DEBUG_BATCH_SIZE = _origDebugBatchSize;
            }
            catch
            {
                // Ignore during teardown.
            }
        }
    }
}
