# To do

- [ ] **People and building chunks.** Collisions between them need work. You should not fall over just because you touch a chunk.
  - Where: `LookForHits` in `Assets/Scripts/PlayerRagdoll.cs` (`HitSpeed` 3.5 m/s, `HitMomentum` 160 kg m/s).
  - Likely cause: it uses the speed between you and the chunk, so running into one that is lying still counts as being hit by it. Normal running is 6 m/s and the boost 9.5, both over the limit. It also looks .5 m around you, wider than the body (.3 m), so passing close can be enough.
  - Idea: only the chunk's own speed toward you should knock you over. A still or slow one should block you, or be stepped over or pushed. Falling debris must still hurt and bury people.
