import json, re, sys, zipfile
from pathlib import Path

root=Path.cwd()
out=(root/sys.argv[1]).resolve()
assert out.is_relative_to((root/'artifacts').resolve()) and out != (root/'artifacts').resolve()
out.mkdir(parents=True,exist_ok=False)
old=root/'output/ai-submissions-v1.2.0'
for folder,label,marker in [('engineering','前线组网','NETWORK'),('central','机动增援','MOBILE')]:
    source=(old/folder/'ai.cpp').read_text(encoding='utf-8-sig')
    def block(before, after, code):
        global source
        a=source.index(before); b=source.index(after,a+len(before))
        source=source[:a]+code+'\n'+source[b:]
    source=source.replace('#include <vector>','#include <vector>\n#include <iostream>')
    source=source.replace('// Official showcase policy, inlined for a two-file upload.',
                          '// Frontline-series v2 strategy, inlined for a two-file local test submission.')
    block('    void refill(', '    Cell deliveryPoint', r'''    void refill(const tsr::json& unit) {
        Cell from = position(unit), goal = nearest(from, depots);
        int best = 100000;
        int tick = client.frame().at("tick");
        for (const auto& stock : client.frame().at("resources")) {
            if (stock.at("side") != client.side() || stock.at("amount").get<int>() <= 0 ||
                stock.value("availableTick",0) > tick || stock.at("kind") != "depot") continue;
            const Cell at = position(stock);
            const int cost = distance2(from, at);
            if (cost < best) { best = cost; goal = at; }
        }
        if (!same(from, goal)) go(unit, goal);
        else if (best != 100000) client.pickup(unit.at("id"));
    }
''')
    source=source.replace('    Cell deliveryPoint(const tsr::json& unit, bool secret) const {','    Cell deliveryPointAt(Cell from, bool secret) const {')
    source=source.replace('int best = distance2(position(unit), home);','int best = distance2(from, home);')
    source=source.replace('int cost = distance2(position(unit), position(node));','int cost = distance2(from, position(node));')
    source=source.replace('Cell goal = deliveryPoint(unit, secret);','Cell goal = deliveryPointAt(position(unit), secret);')
    block('        const tsr::json* target = nullptr;\n        for (const auto& message', '    Cell own(',r'''        const tsr::json* target = nullptr;
        int best = -100000;
        const int now = client.frame().at("tick");
        const Cell from = position(unit);
        for (const auto& message : client.frame().at("messages")) {
            if (message.at("side") != client.side() || message.at("kind") != "plain" ||
                message.at("expired").get<bool>() || message.at("deliveredTick").get<int>() >= 0 ||
                message.at("carrierId").get<int>() >= 0 || message.at("stationId").get<int>() >= 0) continue;
            const Cell pickup = position(message), drop = deliveryPointAt(pickup, false);
            const auto manhattan = [](Cell a, Cell b) { return std::abs(a.x-b.x)+std::abs(a.y-b.y); };
            const int eta = 5*(manhattan(from,pickup)+manhattan(pickup,drop))+18;
            const int remain = message.at("createdTick").get<int>() + message.at("deadlineTicks").get<int>() - now;
            if (frontline && eta > remain + 290) continue;
            const int value = (eta <= remain ? 1500 : 1000) - eta - manhattan(from,pickup);
            if (!target || value > best) { target = &message; best = value; }
        }
        if (!target) { go(unit, nearest(position(unit),reports)); return; }
        if (same(position(unit), position(*target))) client.loadMsg(unit.at("id"), target->at("id"));
        else go(unit, position(*target));
    }
''')
    block('    const tsr::json* activeObjective(', '    void frontStation(',r'''    bool covered(Cell at) const {
        for (const auto& node : client.frame().at("nodes")) {
            if (node.at("side") != client.side() || !node.at("active").get<bool>() ||
                !node.at("connectedToHome").get<bool>()) continue;
            const int radius = node.at("radius");
            if (distance2(at,position(node)) <= radius*radius) return true;
        }
        return false;
    }

    int strength(const tsr::json& zone, int side) const {
        return zone.at(side == 0 ? "redStrength" : "blueStrength");
    }

    Cell center(const tsr::json& zone) const {
        return {(zone.at("minX").get<int>() + zone.at("maxX").get<int>()) / 2,
                (zone.at("minY").get<int>() + zone.at("maxY").get<int>()) / 2};
    }

    const tsr::json* activeObjective(int tick) const {
        const tsr::json* chosen = nullptr;
        int best = 1000000;
        for (const auto& zone : client.frame().at("frontline")) {
            if (zone.at("winnerSide").get<int>() >= 0 || zone.at("closesTick").get<int>() - tick < 76) continue;
            const int opens = zone.at("opensTick");
            const Cell at = center(zone);
            const int pressure = strength(zone,1-client.side()) - strength(zone,client.side());
            const int local = std::abs(at.x-home.x);
            int cost = opens + local - (covered(at) ? 24 : 0);
            if (style == 1) cost += std::max(0,pressure)*17 - (covered(at) ? 18 : 0);
            if (zone.at("progressSide") == client.side() && zone.at("heldTicks").get<int>() > 0) cost -= 70;
            if (!chosen || cost < best) { chosen = &zone; best = cost; }
        }
        return chosen;
    }

    const tsr::json* secondObjective(int tick, const tsr::json* primary) const {
        if (style != 1 || !primary || primary->at("opensTick").get<int>() > tick) return nullptr;
        const int ours = strength(*primary,client.side()), theirs = strength(*primary,1-client.side());
        if (ours < 4 || ours - theirs < 3) return nullptr;
        for (const auto& zone : client.frame().at("frontline"))
            if (&zone != primary && zone.at("opensTick") == primary->at("opensTick") &&
                zone.at("winnerSide").get<int>() < 0 && zone.at("closesTick").get<int>()-tick > 160 &&
                strength(zone,1-client.side()) < 2 && covered(center(zone))) return &zone;
        return nullptr;
    }

    Cell frontCell(const tsr::json& zone, int slot) const {
        // Keep slots separated by row and choose a connected square in each lane.
        const int offsets[] = {1,3,2,4,0,5,5};
        const int minX = zone.at("minX"), maxX = zone.at("maxX");
        const int minY = zone.at("minY"), maxY = zone.at("maxY");
        const int y = client.side()==0 ? minY+offsets[slot] : maxY-offsets[slot];
        const int anchor = client.side()==0 ? minX+(slot%2) : maxX-(slot%2);
        Cell bestCell{anchor,y};
        int best = 1000;
        for (int x=minX;x<=maxX;++x) {
            const Cell at{x,y};
            if (!buildable(at)) continue;
            const int cost = std::abs(x-anchor) + (covered(at) ? 0 : 10);
            if (cost < best) { best = cost; bestCell = at; }
        }
        return bestCell;
    }
''')
    source=source.replace('const auto* objective = frontline ? activeObjective(tick) : nullptr;',
                          'const auto* objective = frontline ? activeObjective(tick) : nullptr;\n        const auto* secondary = frontline ? secondObjective(tick, objective) : nullptr;')
    source=source.replace('if (frontline) frontOrder(unit, index, role, tick, objective);',
                          'if (frontline) frontOrder(unit, index, role, tick, secondary && role == 0 && index > 0 ? secondary : objective);')
    n=0 if folder=='engineering' else 1
    previous='int main() { return showcase::run('+str(n)+'); }'
    assert source.count(previous)==1
    source=source.replace(previous,'int main() { std::cerr << "LOCAL_V2_'+marker+'\\n"; return showcase::run('+str(n)+'); }')
    manifest={'schema':'tsr-submission-v1','name':label+'·加难版','version':'2.0.0-qa.1','entry':'ai.cpp',
        'description':'加难规则下的本地挑战样例；并未发布为正式对手。'}
    path=out/folder
    path.mkdir()
    (path/'ai.cpp').write_text(source,encoding='utf-8')
    (path/'manifest.json').write_text(json.dumps(manifest,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    with zipfile.ZipFile(out/(label+'-加难版-v2.0.0-qa.1.zip'),'x',zipfile.ZIP_DEFLATED) as z:
        for item in ('ai.cpp','manifest.json'): z.write(path/item,item)
print('Two upgraded local test packages generated')