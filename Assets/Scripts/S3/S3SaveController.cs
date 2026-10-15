using System;
using System.Collections.Generic;
using System.Linq;
using Aqua.S1;
using UnityEngine;

namespace Aqua.S3
{
    public sealed partial class S3BuildController
    {
        private GameObject restorePreparedRoot;
        private S3HullRuntime restorePreparedHull;

        // The S4 save participant prepares against this same candidate before
        // either system commits. Never bind a candidate session to the live hull.
        public S3HullRuntime PreparedRestoreHull => restorePreparedRoot != null ? restorePreparedHull : null;

        public void ExtendSave(S1SaveData data)
        {
            if (!IsReadyToSave) throw new InvalidOperationException("S3_SAVE_NOT_READY");
            data.schemaVersion = S1SaveService.BaseSchemaVersion;
            data.baseWorld = S3SaveCodec.Capture(construction, productionQueue, npcs, raftRoot.position, hull.Health, purifier);
            data.baseWorld.oceanWorld = Aqua.Core.AquaOceanWorld.Enabled;
            data.production = new S1ProductionState();
            data.facilities = S3SaveCodec.Facilities(data.baseWorld);
            data.campfireBuilt = construction.Modules.Any(module => module.Kind == S3ModuleKind.Campfire && module.IsComplete);
        }

        public Action PrepareRestore(S1SaveData source)
        {
            CancelRestore();
            if (!initialized) TryInitialize();
            if (!initialized) throw new InvalidOperationException("S3_RESTORE_NOT_READY");
            var data = S3SaveCodec.Migrate(source, runtimeConfig);
            var valid = new S1SaveService().Validate(data);
            if (!valid.Succeeded) throw new InvalidOperationException(valid.Message);
            var world = data.baseWorld;
            var records = world.modules.Select(S3SaveCodec.ToRecord).ToList();
            var candidateConstruction = S3ConstructionRuntime.FromRecords(records);
            var candidateQueue = new S3ProductionQueue(runtimeConfig); candidateQueue.Restore(world.jobs);
            var purifierRecipe = LookupRecipe("clean_water_batch");
            var candidatePurifier = new S3PurifierRuntime(purifierRecipe == null ? 30f : purifierRecipe.productionSeconds);
            candidatePurifier.Restore(world.purifier);
            var candidateHull = new S3HullRuntime(runtimeConfig); candidateHull.Restore(world.hullHealth);
            var candidateNpcs = new S3NpcRuntime(); candidateNpcs.Restore(world.npcs);
            var prepared = new GameObject("S3_RestorePrepared"); prepared.SetActive(false);
            restorePreparedRoot = prepared;
            restorePreparedHull = candidateHull;
            try
            {
                foreach (var record in records)
                {
                    var existing = record.IsCore ? construction.FindById(record.Id)?.View : null;
                    var prefab = existing != null ? existing : ValidPrefabs().FirstOrDefault(view => view.GetComponent<S3ModuleMarker>().Kind == record.Kind);
                    if (prefab == null) throw new InvalidOperationException("S3_RESTORE_PREFAB_MISSING");
                    var view = Instantiate(prefab, prepared.transform, false);
                    view.name = "S3_Placed_" + record.Id;
                    S3GridCoordinates.TryGetFootprintCenterLocal(record.AnchorCell, S3ModuleCatalog.GetSpecification(record.Kind).Footprint,
                        record.RotationQuarterTurns, out var local);
                    if (record.Layer == S3ModuleLayer.Edge)
                        S3GridCoordinates.TryGetWallEdgeCenterLocal(record.AnchorCell, record.WallEdge, 0, out local, out _);
                    view.transform.localPosition = local;
                    view.transform.localRotation = Quaternion.Euler(0, record.RotationQuarterTurns * 90, 0);
                    record.View = view;
                    (view.GetComponent<S3PlacedModule>() ?? view.AddComponent<S3PlacedModule>()).Configure(record);
                }
            }
            catch { CancelRestore(); throw; }
            var committed = false;
            return () =>
            {
                if (committed) return;
                if (restorePreparedRoot != prepared || prepared == null)
                    throw new InvalidOperationException("S3_RESTORE_CANCELLED");
                committed = true;
                ExitBuildMode(); steering = false;
                S1GameManager.UnregisterPanelCloser(CloseSteeringLayer);
                foreach (var old in construction.Modules)
                    if (old.View != null) { old.View.SetActive(false); Destroy(old.View); }
                construction = candidateConstruction; productionQueue = candidateQueue; purifier = candidatePurifier; hull = candidateHull; npcs = candidateNpcs;
                raftRoot.position = world.hullPosition;
                foreach (var record in construction.Modules)
                {
                    record.View.transform.SetParent(raftRoot, false);
                    record.View.SetActive(true); UpdateModuleState(record);
                }
                Destroy(prepared); restorePreparedRoot = null; restorePreparedHull = null;
                SyncFacilities(); UpdateNpcViews();
                Physics.SyncTransforms();
            };
        }

        public void CancelRestore()
        {
            if (restorePreparedRoot != null) { restorePreparedRoot.SetActive(false); Destroy(restorePreparedRoot); }
            restorePreparedRoot = null;
            restorePreparedHull = null;
        }
    }
}
