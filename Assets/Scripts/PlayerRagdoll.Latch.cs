using System;
using System.Collections.Generic;
using AlliantTower;
using UnityEngine;

namespace CedarRally
{
    /// <summary>
    /// Lets a ragdolling player hold Space to latch both hands onto buildings,
    /// intact pieces, skywalks, or flying debris and ride along with them.
    /// </summary>
    public partial class PlayerRagdoll
    {
        const float LatchReach = 1.25f, HandReach = 0.72f;
        const float LatchGraceAfterFall = 0.08f, LatchReleaseCooldown = 0.22f, LatchClimbDelay = 0.16f;
        const float NormalMaxLinearVelocity = 35f, LatchedMaxLinearVelocity = 95f;
        const float HandSpread = 0.16f, HandSurfaceOffset = 0.05f;
        const float DynamicMassScale = 0.12f;

        static readonly List<PlayerRagdoll> activeRagdolls = new();
        static readonly Vector3[] NonConvexDirs =
        {
            Vector3.right, Vector3.left,
            Vector3.up, Vector3.down,
            Vector3.forward, Vector3.back,
            new Vector3(1, 0, 1).normalized,
            new Vector3(-1, 0, 1).normalized,
            new Vector3(1, 0, -1).normalized,
            new Vector3(-1, 0, -1).normalized
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetLatchRegistry() => activeRagdolls.Clear();

        public bool Latched => latchedTransform != null;
        public bool CanLatch => !Latched && canLatch;
        public bool RidingDebris => Latched && latchedBody != null && !latchedBody.isKinematic
            && latchedBody.linearVelocity.sqrMagnitude > 2.25f;
        public bool CanClimbFromLatch => Latched && !RidingDebris
            && (!latchedBody || latchedBody.isKinematic || latchedBody.linearVelocity.sqrMagnitude < 1f);
        public Piece LatchedPiece => latchedPiece;

        readonly Collider[] latchHits = new Collider[48];
        bool canLatch;
        float latchCooldown, latchedAt;
        float handLimit = 0.06f, chestLimit = 0.65f;
        Transform latchedTransform;
        Collider latchedCollider;
        Piece latchedPiece;
        Rigidbody latchedBody;
        Vector3 grabLocalLeft, grabLocalRight, grabLocalCenter, grabLocalNormal, lastGrabWorld;
        ConfigurableJoint leftHandJoint, rightHandJoint, chestTether;

        void RegisterLatchRagdoll()
        {
            if (!activeRagdolls.Contains(this)) activeRagdolls.Add(this);
        }

        void UnregisterLatchRagdoll()
        {
            activeRagdolls.Remove(this);
        }

        internal static void OnPieceBodyReady(Piece piece)
        {
            if (!piece || !piece.Body) return;
            for (int i = activeRagdolls.Count - 1; i >= 0; i--)
            {
                var r = activeRagdolls[i];
                if (r && r.Latched && r.latchedPiece == piece && r.latchedBody != piece.Body)
                    r.RebindLatchBody(piece.Body);
            }
        }

        internal static void OnColliderReplaced(Collider oldCollider)
        {
            if (!oldCollider) return;
            for (int i = activeRagdolls.Count - 1; i >= 0; i--)
            {
                var r = activeRagdolls[i];
                if (!r || !r.Latched || r.latchedCollider != oldCollider) continue;
                Vector3 worldGrab = r.latchedTransform
                    ? r.latchedTransform.TransformPoint(r.grabLocalCenter)
                    : r.lastGrabWorld;
                if (!r.TryTransferLatch(worldGrab, oldCollider))
                    r.ReleaseLatch(false);
            }
        }

        bool UpdateLatch(bool wantLatch)
        {
            if (Latched)
            {
                if (!wantLatch || player.Eliminated)
                {
                    ReleaseLatch(!wantLatch && !player.Eliminated);
                    return false;
                }

                if (!latchedTransform)
                {
                    if (!TryTransferLatch(lastGrabWorld, latchedCollider))
                    {
                        ReleaseLatch(false);
                        return false;
                    }
                }
                else if (!latchedCollider || !latchedCollider.enabled)
                {
                    Vector3 worldGrab = latchedTransform.TransformPoint(grabLocalCenter);
                    if (!TryTransferLatch(worldGrab, latchedCollider))
                    {
                        ReleaseLatch(false);
                        return false;
                    }
                }

                if (latchedPiece && latchedPiece.Body != latchedBody)
                    RebindLatchBody(latchedPiece.Body);
                else if (!latchedPiece && latchedCollider && latchedCollider.attachedRigidbody != latchedBody)
                    RebindLatchBody(latchedCollider.attachedRigidbody);

                if (!latchedBody && latchedTransform)
                {
                    if (leftHandJoint) leftHandJoint.connectedAnchor = latchedTransform.TransformPoint(grabLocalLeft);
                    if (rightHandJoint) rightHandJoint.connectedAnchor = latchedTransform.TransformPoint(grabLocalRight);
                    if (chestTether) chestTether.connectedAnchor = latchedTransform.TransformPoint(grabLocalCenter);
                }

                float nextHandLimit = Mathf.MoveTowards(handLimit, 0.06f, 6f * Time.fixedDeltaTime);
                if (!Mathf.Approximately(nextHandLimit, handLimit))
                {
                    handLimit = nextHandLimit;
                    var lim = new SoftJointLimit { limit = handLimit };
                    if (leftHandJoint) leftHandJoint.linearLimit = lim;
                    if (rightHandJoint) rightHandJoint.linearLimit = lim;
                }
                float nextChestLimit = Mathf.MoveTowards(chestLimit, 0.65f, 5f * Time.fixedDeltaTime);
                if (!Mathf.Approximately(nextChestLimit, chestLimit))
                {
                    chestLimit = nextChestLimit;
                    if (chestTether) chestTether.linearLimit = new SoftJointLimit { limit = chestLimit };
                }

                lastGrabWorld = latchedTransform.TransformPoint(grabLocalCenter);
                downSince = Time.time;
                stillSince = Time.time;
                if (!SessionManager.IsReplica || player.IsLocal)
                {
                    if (CanClimbFromLatch && player.Command.Move.y > 0.25f && Time.time - latchedAt >= LatchClimbDelay
                        && TryStartClimbFromLatch())
                        return true;
                }
                SwingWhileLatched(player.Command.Move);
                return true;
            }

            if (Time.time < latchCooldown || SinceFall < LatchGraceAfterFall || player.Flying || player.Eliminated)
            {
                canLatch = false;
                return false;
            }

            if (FindLatchTarget(out var col, out var point, out var normal))
            {
                canLatch = true;
                if (wantLatch)
                {
                    AttachLatch(col, point, normal, true);
                    return true;
                }
            }
            else
            {
                canLatch = false;
            }

            return false;
        }

        bool IsLatchable(Collider col, Vector3 normal)
        {
            if (!col || !col.enabled || col.isTrigger) return false;
            if (col.transform.IsChildOf(transform) || col.gameObject.layer == Player.Layer) return false;
            if (col.GetComponentInParent<RallyCar>() != null) return false;

            string objName = col.gameObject.name;
            if (objName == "Pad" || objName == "Debris floor"
                || objName.IndexOf("boundary", StringComparison.OrdinalIgnoreCase) >= 0
                || objName.IndexOf("Road closure", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            if (col.TryGetComponent<Piece>(out _)
                || col.TryGetComponent<BreakableBuilding>(out _)
                || col.TryGetComponent<Skywalk>(out _))
                return true;

            return Mathf.Abs(normal.y) < 0.55f;
        }

        static bool IsConvexCollider(Collider col) =>
            col is BoxCollider || col is SphereCollider || col is CapsuleCollider
            || (col is MeshCollider mc && mc.convex);

        bool TryClosestSurfacePoint(Collider col, Vector3 from, float maxDist, out Vector3 point, out Vector3 normal)
        {
            point = from;
            normal = Vector3.up;
            if (!col || !col.enabled) return false;

            if (IsConvexCollider(col))
            {
                point = col.ClosestPoint(from);
                Vector3 delta = from - point;
                if (delta.sqrMagnitude > maxDist * maxDist) return false;
                if (delta.sqrMagnitude > 1e-6f)
                {
                    normal = delta.normalized;
                    return true;
                }

                Vector3 outDir = from - col.bounds.center;
                outDir = outDir.sqrMagnitude > 1e-6f ? outDir.normalized : Vector3.up;
                if (col.Raycast(new Ray(from + outDir * 0.6f, -outDir), out var insideHit, 1.2f))
                {
                    point = insideHit.point;
                    normal = insideHit.normal;
                }
                else
                {
                    point = from;
                    normal = outDir;
                }
                return true;
            }

            // Non-convex MeshCollider: never call ClosestPoint (Unity warns and returns 'from').
            Vector3 boundsPt = col.bounds.ClosestPoint(from);
            if ((boundsPt - from).sqrMagnitude > maxDist * maxDist) return false;

            float bestDist = float.MaxValue;
            Vector3 bestPt = from;
            Vector3 bestNrm = Vector3.up;

            void Probe(Vector3 dir)
            {
                if (dir.sqrMagnitude < 1e-6f) return;
                if (col.Raycast(new Ray(from, dir.normalized), out var hit, maxDist) && hit.distance < bestDist)
                {
                    bestDist = hit.distance;
                    bestPt = hit.point;
                    bestNrm = hit.normal;
                }
            }

            Probe(boundsPt - from);
            if (chestBody && chestBody.linearVelocity.sqrMagnitude > 0.25f)
                Probe(chestBody.linearVelocity);
            else if (parts.Count > 0 && parts[0].linearVelocity.sqrMagnitude > 0.25f)
                Probe(parts[0].linearVelocity);

            for (int i = 0; i < NonConvexDirs.Length; i++)
                Probe(NonConvexDirs[i]);

            if (bestDist < float.MaxValue)
            {
                point = bestPt;
                normal = bestNrm;
                return true;
            }

            return false;
        }

        bool FindLatchTarget(out Collider bestCol, out Vector3 bestPoint, out Vector3 bestNormal, Collider exclude = null)
        {
            bestCol = null;
            bestPoint = Vector3.zero;
            bestNormal = Vector3.up;
            if (!chestBody || !leftForearm || !rightForearm) return false;

            Vector3 chestPos = chestBody.position;
            Vector3 leftHandWorld = leftForearm.transform.TransformPoint(leftHandLocal);
            Vector3 rightHandWorld = rightForearm.transform.TransformPoint(rightHandLocal);

            int count = Physics.OverlapSphereNonAlloc(chestPos, LatchReach, latchHits, Player.World, QueryTriggerInteraction.Ignore);
            float bestScore = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                var col = latchHits[i];
                if (!col || col == exclude) continue;

                bool hit = TryClosestSurfacePoint(col, chestPos, LatchReach, out var pt, out var nrm);
                if (!hit)
                {
                    bool hitL = TryClosestSurfacePoint(col, leftHandWorld, HandReach, out var ptL, out var nrmL);
                    bool hitR = TryClosestSurfacePoint(col, rightHandWorld, HandReach, out var ptR, out var nrmR);
                    if (hitL && hitR)
                    {
                        float dL = (ptL - chestPos).sqrMagnitude;
                        float dR = (ptR - chestPos).sqrMagnitude;
                        pt = dL <= dR ? ptL : ptR;
                        nrm = dL <= dR ? nrmL : nrmR;
                        hit = true;
                    }
                    else if (hitL) { pt = ptL; nrm = nrmL; hit = true; }
                    else if (hitR) { pt = ptR; nrm = nrmR; hit = true; }
                }

                if (!hit || !IsLatchable(col, nrm)) continue;

                float score = Vector3.Distance(chestPos, pt);
                if (col.TryGetComponent(out Piece p) && p.IsBroken && p.Body && !p.Body.isKinematic)
                    score -= 0.30f;

                if (score < bestScore)
                {
                    bestScore = score;
                    bestCol = col;
                    bestPoint = pt;
                    bestNormal = nrm;
                }
            }

            return bestCol != null;
        }

        Vector3 ProjectHandPoint(Collider col, Vector3 raw, Vector3 fallback, Vector3 normal)
        {
            if (IsConvexCollider(col))
                return col.ClosestPoint(raw) + normal * HandSurfaceOffset;

            if (col.Raycast(new Ray(raw + normal * 0.3f, -normal), out var hit, 0.65f))
                return hit.point + hit.normal * HandSurfaceOffset;

            return fallback + normal * HandSurfaceOffset;
        }

        void AttachLatch(Collider col, Vector3 point, Vector3 normal, bool playSound)
        {
            bool wasLatched = Latched;
            ReleaseLatch(false);
            if (!wasLatched) latchedAt = Time.time;

            if (normal.sqrMagnitude < 1e-6f) normal = Vector3.up;
            else normal.Normalize();

            Vector3 tangent = Vector3.Cross(normal, Vector3.up);
            if (tangent.sqrMagnitude < 1e-4f) tangent = Vector3.Cross(normal, Vector3.right);
            tangent.Normalize();

            Vector3 leftWorld = ProjectHandPoint(col, point - tangent * HandSpread, point, normal);
            Vector3 rightWorld = ProjectHandPoint(col, point + tangent * HandSpread, point, normal);
            Vector3 centerWorld = (leftWorld + rightWorld) * 0.5f;

            latchedCollider = col;
            latchedTransform = col.transform;
            latchedPiece = col.GetComponent<Piece>();
            if (latchedPiece) latchedPiece.AddLatch();

            grabLocalLeft = latchedTransform.InverseTransformPoint(leftWorld);
            grabLocalRight = latchedTransform.InverseTransformPoint(rightWorld);
            grabLocalCenter = latchedTransform.InverseTransformPoint(centerWorld);
            grabLocalNormal = latchedTransform.InverseTransformDirection(normal);
            lastGrabWorld = centerWorld;

            foreach (var r in parts)
                if (r) r.maxLinearVelocity = LatchedMaxLinearVelocity;

            if (latchedCollider.enabled)
            {
                if (chestCol && chestCol.enabled) Physics.IgnoreCollision(chestCol, latchedCollider, true);
                if (leftArmCol && leftArmCol.enabled) Physics.IgnoreCollision(leftArmCol, latchedCollider, true);
                if (rightArmCol && rightArmCol.enabled) Physics.IgnoreCollision(rightArmCol, latchedCollider, true);
            }

            float leftDist = leftForearm ? Vector3.Distance(leftForearm.transform.TransformPoint(leftHandLocal), leftWorld) : 0.06f;
            float rightDist = rightForearm ? Vector3.Distance(rightForearm.transform.TransformPoint(rightHandLocal), rightWorld) : 0.06f;
            handLimit = Mathf.Clamp(Mathf.Max(leftDist, rightDist), 0.06f, 1.35f);
            float chestDist = chestBody ? Vector3.Distance(chestBody.transform.TransformPoint(chestTetherLocal), centerWorld) : 0.65f;
            chestLimit = Mathf.Clamp(chestDist, 0.65f, 1.35f);

            Rigidbody targetBody = latchedPiece ? latchedPiece.Body : col.attachedRigidbody;
            BindLatchJoints(targetBody);
            if (targetBody && !targetBody.isKinematic && targetBody.linearVelocity.sqrMagnitude > 4f)
            {
                foreach (var part in parts)
                    if (part) part.linearVelocity = Vector3.Lerp(part.linearVelocity, targetBody.GetPointVelocity(part.worldCenterOfMass), 0.5f);
            }
            downSince = Time.time;
            stillSince = Time.time;
            canLatch = false;

            if (playSound && player && player.IsLocal && GameAudio.Instance && latchClips != null && latchClips.Length > 0)
                GameAudio.Instance.Play(latchClips[0], centerWorld, 0.42f, 0.78f, 6);
        }

        void DestroyLatchJoint(ref ConfigurableJoint joint)
        {
            if (!joint) return;
            if (Application.isPlaying) Destroy(joint);
            else DestroyImmediate(joint);
            joint = null;
        }

        void BindLatchJoints(Rigidbody targetBody)
        {
            DestroyLatchJoint(ref leftHandJoint);
            DestroyLatchJoint(ref rightHandJoint);
            DestroyLatchJoint(ref chestTether);

            latchedBody = targetBody;
            if (!latchedTransform || !chestBody || !leftForearm || !rightForearm) return;

            bool dynamicTarget = targetBody && !targetBody.isKinematic;
            float massScale = dynamicTarget ? DynamicMassScale : 1f;

            Vector3 anchorLeft = targetBody ? grabLocalLeft : latchedTransform.TransformPoint(grabLocalLeft);
            Vector3 anchorRight = targetBody ? grabLocalRight : latchedTransform.TransformPoint(grabLocalRight);
            Vector3 anchorCenter = targetBody ? grabLocalCenter : latchedTransform.TransformPoint(grabLocalCenter);

            leftHandJoint = BuildHandJoint(leftForearm, leftHandLocal, targetBody, anchorLeft, massScale, handLimit);
            rightHandJoint = BuildHandJoint(rightForearm, rightHandLocal, targetBody, anchorRight, massScale, handLimit);
            chestTether = BuildChestTether(chestBody, chestTetherLocal, targetBody, anchorCenter, massScale, chestLimit);
        }

        void RebindLatchBody(Rigidbody targetBody)
        {
            if (!Latched) return;
            bool wasStatic = !latchedBody || latchedBody.isKinematic;
            BindLatchJoints(targetBody);
            if (wasStatic && targetBody && !targetBody.isKinematic && targetBody.linearVelocity.sqrMagnitude > 1f)
            {
                foreach (var part in parts)
                    if (part) part.linearVelocity = Vector3.Lerp(part.linearVelocity, targetBody.GetPointVelocity(part.worldCenterOfMass), 0.85f);
            }
        }

        static ConfigurableJoint BuildHandJoint(Rigidbody limb, Vector3 anchor, Rigidbody targetBody, Vector3 connectedAnchor, float massScale, float limit)
        {
            var j = limb.gameObject.AddComponent<ConfigurableJoint>();
            j.autoConfigureConnectedAnchor = false;
            j.anchor = anchor;
            j.connectedBody = targetBody;
            j.connectedAnchor = connectedAnchor;
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Limited;
            j.angularXMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Free;
            j.linearLimit = new SoftJointLimit { limit = limit };
            j.projectionMode = JointProjectionMode.PositionAndRotation;
            j.projectionDistance = 0.10f;
            j.enableCollision = false;
            j.connectedMassScale = massScale;
            return j;
        }

        static ConfigurableJoint BuildChestTether(Rigidbody chest, Vector3 anchor, Rigidbody targetBody, Vector3 connectedAnchor, float massScale, float limit)
        {
            var j = chest.gameObject.AddComponent<ConfigurableJoint>();
            j.autoConfigureConnectedAnchor = false;
            j.anchor = anchor;
            j.connectedBody = targetBody;
            j.connectedAnchor = connectedAnchor;
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Limited;
            j.angularXMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Free;
            j.linearLimit = new SoftJointLimit { limit = limit };
            j.projectionMode = JointProjectionMode.PositionAndRotation;
            j.projectionDistance = 0.15f;
            j.enableCollision = false;
            j.connectedMassScale = massScale;
            return j;
        }

        bool TryTransferLatch(Vector3 worldGrab, Collider oldCollider)
        {
            BreakableWall prevWall = latchedPiece ? latchedPiece.Wall : null;
            StructureGraph prevGraph = latchedPiece ? latchedPiece.Structure : null;

            int count = Physics.OverlapSphereNonAlloc(worldGrab, 2.75f, latchHits, Player.World, QueryTriggerInteraction.Ignore);
            Collider bestCol = null;
            Vector3 bestPt = worldGrab;
            Vector3 bestNrm = Vector3.up;
            float bestScore = float.MaxValue;

            for (int i = 0; i < count; i++)
            {
                var col = latchHits[i];
                if (!col || col == oldCollider || !col.enabled || col.isTrigger) continue;
                if (!col.TryGetComponent(out Piece p)) continue;
                if (!TryClosestSurfacePoint(col, worldGrab, 3.0f, out var pt, out var nrm)) continue;

                float score = Vector3.Distance(worldGrab, pt);
                if (prevWall && p.Wall == prevWall) score -= 0.8f;
                else if (prevGraph && p.Structure == prevGraph) score -= 0.4f;
                if (p.IsBroken && p.Body && !p.Body.isKinematic) score -= 0.25f;

                if (score < bestScore)
                {
                    bestScore = score;
                    bestCol = col;
                    bestPt = pt;
                    bestNrm = nrm;
                }
            }

            if (!bestCol) return false;
            AttachLatch(bestCol, bestPt, bestNrm, false);
            return true;
        }

        void ReleaseLatch(bool voluntaryPush)
        {
            bool wasLatched = Latched;
            bool wasStatic = !latchedBody || latchedBody.isKinematic || latchedBody.linearVelocity.sqrMagnitude < 4f;

            DestroyLatchJoint(ref leftHandJoint);
            DestroyLatchJoint(ref rightHandJoint);
            DestroyLatchJoint(ref chestTether);

            if (latchedCollider && latchedCollider.enabled)
            {
                if (chestCol && chestCol.enabled) Physics.IgnoreCollision(chestCol, latchedCollider, false);
                if (leftArmCol && leftArmCol.enabled) Physics.IgnoreCollision(leftArmCol, latchedCollider, false);
                if (rightArmCol && rightArmCol.enabled) Physics.IgnoreCollision(rightArmCol, latchedCollider, false);
            }

            if (latchedPiece) latchedPiece.RemoveLatch();

            latchedTransform = null;
            latchedCollider = null;
            latchedPiece = null;
            latchedBody = null;
            canLatch = false;

            foreach (var r in parts)
                if (r) r.maxLinearVelocity = NormalMaxLinearVelocity;

            if (!wasLatched) return;

            downSince = Time.time;
            stillSince = Time.time;

            if (voluntaryPush)
            {
                latchCooldown = Time.time + LatchReleaseCooldown;
                if (wasStatic && view && player.Command.Move.sqrMagnitude > 0.01f)
                {
                    Vector2 input = player.Command.Move;
                    Vector3 dir = Quaternion.Euler(0, view.Yaw, 0) * new Vector3(input.x, 0, input.y).normalized;
                    Push(dir * 2.4f + Vector3.up * 1.4f);
                }
            }
        }

        bool TryStartClimbFromLatch()
        {
            if (!latchedTransform) return false;
            Vector3 worldGrab = latchedTransform.TransformPoint(grabLocalCenter);
            Vector3 worldNormal = latchedTransform.TransformDirection(grabLocalNormal);
            worldNormal = worldNormal.sqrMagnitude > 1e-6f ? worldNormal.normalized : Vector3.up;

            // Case A: near-flat roof/ledge — stand straight up on it if there's room.
            if (worldNormal.y >= 0.55f)
            {
                if (Player.Ground(worldGrab + Vector3.up * 0.55f, 1.1f, out var ground))
                {
                    Vector3 stand = ground + Vector3.up * 0.05f;
                    if ((!PlayableArea.Active || PlayableArea.Contains(stand)) && Player.Clear(stand))
                    {
                        player.StandFromLatch(stand);
                        return true;
                    }
                }
                return false;
            }

            // Case B: building wall — find a clear standing/climbing capsule against the face.
            Vector3 wallOut = Vector3.ProjectOnPlane(worldNormal, Vector3.up);
            if (wallOut.sqrMagnitude < 0.01f) return false;
            wallOut.Normalize();
            Vector3 wallIn = -wallOut;

            bool HasClimbWall(Vector3 feetPos) =>
                (Physics.Raycast(feetPos + Vector3.up * 1.0f, wallIn, out var h1, PlayerWalk.Radius + 0.30f, Player.World, QueryTriggerInteraction.Ignore)
                    && Mathf.Abs(h1.normal.y) < 0.28f && Vector3.Dot(h1.normal, wallIn) < -0.72f && (!h1.rigidbody || h1.rigidbody.isKinematic))
                || (Physics.Raycast(feetPos + Vector3.up * 0.38f, wallIn, out var h2, PlayerWalk.Radius + 0.30f, Player.World, QueryTriggerInteraction.Ignore)
                    && Mathf.Abs(h2.normal.y) < 0.28f && Vector3.Dot(h2.normal, wallIn) < -0.72f && (!h2.rigidbody || h2.rigidbody.isKinematic));

            Vector3 ledgeProbe = worldGrab + wallIn * (PlayerWalk.Radius + 0.14f) + Vector3.up * 0.95f;
            bool hasLedge = Player.Ground(ledgeProbe, 1.35f, out var top)
                && (!PlayableArea.Active || PlayableArea.Contains(top))
                && Player.Clear(top + Vector3.up * 0.06f);

            float[] dyOffsets = { -1.10f, -0.85f, -0.55f, -0.25f, 0.05f };
            float[] outPads = { 0.06f, 0.14f };

            foreach (float dy in dyOffsets)
            {
                foreach (float outPad in outPads)
                {
                    Vector3 candidate = worldGrab + wallOut * (PlayerWalk.Radius + outPad) + Vector3.up * dy;
                    if (PlayableArea.Active && !PlayableArea.Contains(candidate)) continue;
                    if (!Player.Clear(candidate)) continue;
                    if (HasClimbWall(candidate))
                    {
                        player.ClimbFromLatch(candidate, wallIn);
                        return true;
                    }
                    if (hasLedge)
                    {
                        player.StandFromLatch(top + Vector3.up * 0.06f);
                        return true;
                    }
                }
            }

            if (hasLedge)
            {
                player.StandFromLatch(top + Vector3.up * 0.06f);
                return true;
            }

            return false;
        }

        void SwingWhileLatched(Vector2 input)
        {
            if (input.sqrMagnitude < 0.001f || !view) return;
            Vector3 dir = Quaternion.Euler(0, view.Yaw, 0) * new Vector3(input.x, 0, input.y).normalized;
            if (parts.Count > 0 && parts[0]) parts[0].AddForce(dir * 4.5f, ForceMode.Acceleration);
            if (leftThigh && leftThigh.TryGetComponent(out Rigidbody lt)) lt.AddForce(dir * 4.5f, ForceMode.Acceleration);
            if (rightThigh && rightThigh.TryGetComponent(out Rigidbody rt)) rt.AddForce(dir * 4.5f, ForceMode.Acceleration);
            if (leftKnee && leftKnee.TryGetComponent(out Rigidbody lk)) lk.AddForce(dir * 4.5f, ForceMode.Acceleration);
            if (rightKnee && rightKnee.TryGetComponent(out Rigidbody rk)) rk.AddForce(dir * 4.5f, ForceMode.Acceleration);
        }
    }
}
