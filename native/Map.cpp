#include "Map.hpp"

#include <algorithm>
#include <array>
#include <numbers>

namespace qm {
namespace {
constexpr float rad = std::numbers::pi_v<float> / 180;
constexpr Tint ink{.004f,.009f,.010f}, gold{.90f,.57f,.20f}, bone{.94f,.86f,.65f};
constexpr int sides = 72;
const auto rim = [] {
    std::array<Vec2, sides> ring;
    for (int i = 0; i < sides; ++i) ring[i] = {std::sin(i * 5 * rad), -std::cos(i * 5 * rad)};
    return ring;
}();
Vec2 operator+(Vec2 a, Vec2 b) { return {a.x+b.x, a.y+b.y}; }
Vec2 operator-(Vec2 a, Vec2 b) { return {a.x-b.x, a.y-b.y}; }
Vec2 operator*(Vec2 a, float k) { return {a.x*k, a.y*k}; }
float dot(Vec2 a, Vec2 b) { return a.x*b.x + a.y*b.y; }
float distance2(Point a, Point b) {
    const float x = a.x-b.x, y = a.y-b.y, z = a.z-b.z;
    return x*x + y*y + z*z;
}
void fill(Mesh& m, Vec2 a, Vec2 b, Vec2 c, Tint color) {
    m.push_back({{a,{},color},{b,{},color},{c,{},color}});
}
void stroke(Mesh& m, Vec2 a, Vec2 b, float width, Tint color) {
    const Vec2 d = b-a;
    const float len = std::sqrt(dot(d,d));
    if (len < .01f) return;
    const Vec2 n = Vec2{-d.y,d.x} * (.5f*width/len);
    fill(m,a-n,b-n,b+n,color);
    fill(m,a-n,b+n,a+n,color);
}

// Clip only faces crossing the rim. Each plane can add at most one vertex.
void clipped(Mesh& m, Vec2 center, float r, Vec2 a, Vec2 b, Vec2 c, Tint color) {
    if (std::max({dot(a,a),dot(b,b),dot(c,c)}) <= r*r*.998f) {
        fill(m,center+a,center+b,center+c,color);
        return;
    }
    Vec2 first[sides+3], second[sides+3];
    Vec2 *in = first, *out = second;
    in[0]=a; in[1]=b; in[2]=c;
    int count = 3;
    for (const auto n : rim) {
        int size = 0;
        Vec2 prev = in[count-1];
        float last = dot(prev,n)-r;
        for (int i=0; i<count; ++i) {
            const float d = dot(in[i],n)-r;
            if ((last>0) != (d>0)) out[size++]=prev+(in[i]-prev)*(last/(last-d));
            if (d<=0) out[size++]=in[i];
            prev=in[i];
            last=d;
        }
        if (size<3) return;
        std::swap(in,out);
        count=size;
    }
    for (int i=2; i<count; ++i) fill(m,center+in[0],center+in[i-1],center+in[i],color);
}
}

bool View::valid() const {
    return width>=480 && height>=360 && width<=16384 && height<=16384 &&
           range>=15 && range<=180 && std::abs(player.x)<2000 && std::abs(player.y)<2000 &&
           std::abs(player.z)<1000 && distance2(player,{})>.01f;
}
bool View::matches(const View& v, float tolerance) const {
    return width==v.width && height==v.height && expanded==v.expanded && range==v.range &&
           distance2(player,v.player)<=tolerance*tolerance;
}
float View::radius() const {
    return expanded ? std::min(width,height)*.41f : std::max(103.5f,height*.11f);
}
Vec2 View::center() const {
    const float inset = radius()+height/120.f;
    return expanded ? Vec2{width*.5f,height*.5f} : Vec2{width-inset,inset};
}

void landscape(const Terrain& terrain, const View& v, Mesh& mesh) {
    mesh.clear();
    if (!v.valid()) return;
    const Vec2 center = v.center();
    const float radius = v.radius(), scale = radius/v.range;
    const float unit = std::max(1.f,std::min(v.width/1920.f,v.height/1080.f));
    for (int i=0; i<sides; ++i)
        fill(mesh,center,center+rim[i]*radius,center+rim[(i+1)%sides]*radius,ink);

    auto local = [&](Point p) { return Vec2{p.x-v.player.x,p.y-v.player.y}*scale; };
    // Draw neighbouring levels first, so a bridge cannot obscure the player's floor.
    Mesh foreground;
    terrain.nearby(v.player,v.range,[&](const Triangle& t) {
        const float dz = (t.a.z+t.b.z+t.c.z)/3 - (v.player.z-.9f);
        if (std::abs(dz)>12 || mesh.size()+foreground.size()>48000) return;
        const bool here = std::abs(dz)<=2.5f;
        const Tint color = here ? Tint{.25f,.39f,.34f} :
                           dz<0 ? Tint{.034f,.083f,.094f} : Tint{.12f,.15f,.13f};
        clipped(here ? foreground : mesh,center,radius-unit,local(t.a),local(t.b),local(t.c),color);
    });
    mesh.insert(mesh.end(),foreground.begin(),foreground.end());
    for (int i=0; i<sides; ++i) {
        const Vec2 edge = center+rim[i]*radius;
        stroke(mesh,edge,center+rim[(i+1)%sides]*radius,2*unit,gold);
        if (i%3==0) stroke(mesh,edge,edge-rim[i]*((i%18==0?8:4)*unit),2*unit,bone);
    }
    const Vec2 north = center+Vec2{0,13*unit-radius};
    auto n = [&](float x,float y) { return north+Vec2{x,y}*unit; };
    fill(mesh,n(-9,-5),n(9,-5),n(0,14),ink);
    fill(mesh,n(-9,-5),n(9,-5),n(0,-13),ink);
    stroke(mesh,n(-3,4),n(-3,-4),1.6f,gold);
    stroke(mesh,n(-3,-4),n(3,4),1.6f,gold);
    stroke(mesh,n(3,4),n(3,-4),1.6f,gold);
}

void PlayerMark::draw(const View& v, float yaw, uint64_t now, Mesh& mesh) {
    mesh.clear();
    if (!v.valid() || !(std::abs(yaw)<100000)) { reset(); return; }
    const auto center = v.center();
    const float u = std::max(1.f,std::min(v.width/1920.f,v.height/1080.f));
    while (!steps.empty() && now-steps.front().time>=10000) steps.pop_front();
    if (!steps.empty() && distance2(steps.back().p,v.player)>100) reset();
    if (steps.empty() || distance2(steps.back().p,v.player)>=.85f*.85f)
        steps.push_back({v.player,now});
    if (steps.size()>256) steps.pop_front();
    auto local = [&](Point p) { return Vec2{p.x-v.player.x,p.y-v.player.y}*(v.radius()/v.range); };
    const float limit = v.radius()-4*u;
    for (size_t i=1; i<steps.size(); ++i) {
        auto a = local(steps[i-1].p), b = local(steps[i].p);
        if (dot(a,a)>limit*limit || dot(b,b)>limit*limit) continue;
        const float fade = std::min(1.f,(10000-(now-steps[i-1].time))/3000.f);
        stroke(mesh,center+a,center+b,3*u,{.02f,.95f,.56f,fade});
    }
    const Vec2 right{std::cos(yaw*rad),std::sin(yaw*rad)}, down{-right.y,right.x};
    for (int layer=0; layer<2; ++layer) {
        const float s = u*(layer?1:1.24f);
        const auto tip = center-down*(15*s), tail = center+down*(6*s);
        for (float side : {-1.f,1.f})
            fill(mesh,tip,center+(right*(side*10)+down*11)*s,tail,layer?gold:ink);
    }
}
}
