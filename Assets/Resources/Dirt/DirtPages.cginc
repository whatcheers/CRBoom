// Finds the soil of a column of the world. See DirtSim.compute: a square of 128 x 128 columns has a page, and page 0 means no soil.
#ifndef DIRT_PAGES
#define DIRT_PAGES
#define PAGE 16384u
StructuredBuffer<uint> _Pages, _Squares; float4 _World;
uint PageAt(int2 s) { return any(s < 0) || any(s >= (int2)_World.xy) ? 0 : _Pages[s.x + (int)_World.x * s.y]; }
uint At(int2 c) { return PageAt(c >> 7) * PAGE + (c.x & 127) + 128 * (c.y & 127); }
int2 WhereIs(uint col) { uint s = _Squares[col / PAGE]; return int2(s & 0xffff, s >> 16) * 128 + int2(col & 127, (col >> 7) & 127); }
StructuredBuffer<float> _Stir;
// 0 to 1: how much the dirt on top of this column is moving. box: low corner and size of the part with grains
float StirAt(int2 c, float4 box) { int2 size = (int2)box.zw, l = c - (int2)box.xy; return size.x == 0 || any(l < 0) || any(l >= size) ? 0 : _Stir[(uint)c.x % (uint)size.x + (uint)size.x * ((uint)c.y % (uint)size.y)]; }
#endif
