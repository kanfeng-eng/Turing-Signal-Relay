// Turing Signal Relay - packaged official showcase strategy.
// Shared policy is inlined so the submission contains only ai.cpp.
#include "turing_sdk.hpp"
#include <algorithm>
#include <cmath>
#include <vector>

// Two readable demonstration strategies. All locations come from the supplied map.
namespace showcase {
struct Cell { int x, y; };
inline Cell position(const tsr::json& value) { return {value.at("x"), value.at("y")}; }
inline int distance2(Cell a, Cell b) { int x = a.x-b.x, y = a.y-b.y; return x*x+y*y; }
inline bool same(Cell a, Cell b) { return a.x == b.x && a.y == b.y; }

class Policy {
    tsr::Client& client;
    int style;
    Cell home, hub;
    std::vector<Cell> reports, depots, relays;
    tsr::json crossing;

    bool buildable(Cell p) const {
        const auto& map = client.initialization().at("map");
        if (p.x < 0 || p.y < 0 || p.x >= map.at("width") || p.y >= map.at("height")) return false;
        char terrain = map.at("rows").at(p.y).get<std::string>()[p.x];
        if (terrain != '0' && terrain != '1') return false;
        for (const auto& site : map.at("sites")) if (same(p, position(site))) return false;
        for (const auto& c : map.at("crossings"))
            if (same(p, {c.at("fromX"), c.at("fromY")}) || same(p, {c.at("toX"), c.at("toY")})) return false;
        return true;
    }
    bool stationed(Cell p) const {
        for (const auto& station : client.frame().at("stations"))
            if (station.at("side") == client.side() && same(p, position(station))) return true;
        return false;
    }
    void go(const tsr::json& unit, Cell goal) {
        if (!same(position(unit), goal)) client.moveTo(unit.at("id"), goal.x, goal.y);
    }
    Cell nearest(Cell from, const std::vector<Cell>& cells) const {
        return *std::min_element(cells.begin(), cells.end(), [from](Cell a, Cell b) {
            return distance2(a, from) < distance2(b, from);
        });
    }
    void refill(const tsr::json& unit) {
        Cell goal = nearest(position(unit), depots);
        if (same(position(unit), goal)) {
            for (const auto& stock : client.frame().at("resources"))
                if (stock.at("side") == client.side() && stock.at("amount").get<int>() > 0 && same(goal, position(stock))) {
                    client.pickup(unit.at("id")); return;
                }
        } else go(unit, goal);
    }
    Cell deliveryPoint(const tsr::json& unit, bool secret) const {
        Cell goal = home;
        int best = distance2(position(unit), home);
        for (const auto& node : client.frame().at("nodes")) {
            if (node.at("side") != client.side() || !node.at("active").get<bool>()) continue;
            if (secret ? node.at("kind") != "communicator" : !node.at("connectedToHome").get<bool>()) continue;
            int cost = distance2(position(unit), position(node));
            if (cost < best || (secret && same(goal, home))) { goal = position(node); best = cost; }
        }
        return goal;
    }
    bool carry(const tsr::json& unit) {
        if (unit.at("messageIds").empty()) return false;
        bool secret = false;
        for (const auto& message : client.frame().at("messages"))
            if (message.at("carrierId") == unit.at("id") && message.at("kind") == "secret" && !message.at("decoded").get<bool>()) secret = true;
        if (secret && unit.at("role") == 0) {
            if (!unit.at("stationActive").get<bool>()) client.setupStation(unit.at("id"));
            else if (unit.at("task") != "decode") client.deliverMsg(unit.at("id"));
            return true;
        }
        Cell goal = deliveryPoint(unit, secret);
        if (same(position(unit), goal)) client.deliverMsg(unit.at("id"));
        else go(unit, goal);
        return true;
    }
    bool suppress(const tsr::json& unit) {
        if (unit.at("suppressReadyTick").get<int>() > client.frame().at("tick").get<int>()) return false;
        for (const auto& enemy : client.frame().at("visibleEnemies"))
            if (enemy.at("stationActive").get<bool>() && distance2(position(unit), position(enemy)) <= 49) {
                client.suppress(unit.at("id"), enemy.at("x"), enemy.at("y")); return true;
            }
        for (const auto& station : client.frame().at("stations"))
            if (station.at("side") != client.side() && distance2(position(unit), position(station)) <= 49) {
                client.suppress(unit.at("id"), station.at("x"), station.at("y")); return true;
            }
        return false;
    }
    void communicator(const tsr::json& unit, int index, int tick) {
        if (unit.at("task") == "decode" || carry(unit)) return;
        if (suppress(unit)) return;
        bool contest = index == 2 && tick >= (style == 0 ? 3600 : 1000);
        if (contest) {
            for (const auto& message : client.frame().at("messages"))
                if ((message.at("kind") == "urgent" || message.at("kind") == "assault") &&
                    !message.at("expired").get<bool>() && message.at("deliveredTick").get<int>() < 0 &&
                    message.at("carrierId").get<int>() < 0 && message.at("stationId").get<int>() < 0 && same(position(unit), hub)) {
                    client.loadMsg(unit.at("id"), message.at("id")); return;
                }
        }
        Cell goal = contest ? hub : reports[index % reports.size()];
        if (!same(position(unit), goal)) go(unit, goal);
        else if (!unit.at("stationActive").get<bool>()) client.setupStation(unit.at("id"));
    }
    void engineer(const tsr::json& unit, int index, int tick) {
        if (index == 1 && !crossing.is_null()) {
            bool built = false;
            for (const auto& bridge : client.frame().at("bridges")) if (bridge.at("crossingId") == crossing.at("id")) built = true;
            if (!built) {
                if (unit.at("materials").get<int>() < 3) { refill(unit); return; }
                Cell bank = {crossing.at("fromX"), crossing.at("fromY")};
                Cell other = {crossing.at("toX"), crossing.at("toY")};
                if (distance2(home, other) < distance2(home, bank)) bank = other;
                if (same(position(unit), bank)) client.buildBridge(unit.at("id"),
                    (crossing.at("fromX").get<int>() + crossing.at("toX").get<int>()) / 2,
                    (crossing.at("fromY").get<int>() + crossing.at("toY").get<int>()) / 2);
                else go(unit, bank);
                return;
            }
        }
        for (std::size_t i = index; i < relays.size(); i += 2)
            if (!stationed(relays[i])) {
                if (unit.at("materials").get<int>() < 2) refill(unit);
                else if (same(position(unit), relays[i])) client.buildRelay(unit.at("id"), relays[i].x, relays[i].y);
                else go(unit, relays[i]);
                return;
            }
        if (tick >= 5400 || unit.at("materials").get<int>() >= 3) go(unit, hub);
        else refill(unit);
    }
    void transporter(const tsr::json& unit, int index, int tick) {
        if (carry(unit)) return;
        if (index == 1 || tick >= 6000) {
            if (client.frame().at("hubMaterials").at(client.side()).get<int>() >= 6) { go(unit, hub); return; }
            if (unit.at("materials").get<int>() < 6 && !same(position(unit), hub)) { refill(unit); return; }
            if (!same(position(unit), hub)) { go(unit, hub); return; }
            if (tick >= 5400 && unit.at("materials").get<int>() > 0) client.deliverMaterials(unit.at("id"));
            return;
        }
        const tsr::json* target = nullptr;
        for (const auto& message : client.frame().at("messages")) {
            if (message.at("kind") != "plain" || message.at("expired").get<bool>() || message.at("deliveredTick").get<int>() >= 0 ||
                message.at("carrierId").get<int>() >= 0 || message.at("stationId").get<int>() >= 0) continue;
            if (!target || distance2(position(unit), position(message)) < distance2(position(unit), position(*target))) target = &message;
        }
        if (!target) { go(unit, reports.back()); return; }
        if (same(position(unit), position(*target))) client.loadMsg(unit.at("id"), target->at("id"));
        else go(unit, position(*target));
    }
public:
    Policy(tsr::Client& value, int variant) : client(value), style(variant) {
        const auto& map = client.initialization().at("map");
        std::vector<Cell> hubs;
        for (const auto& site : map.at("sites")) {
            if (site.at("kind") == "hub") hubs.push_back(position(site));
            if (site.at("side") != client.side()) continue;
            if (site.at("kind") == "headquarters") home = position(site);
            if (site.at("kind") == "report") reports.push_back(position(site));
            if (site.at("kind") == "depot") depots.push_back(position(site));
        }
        if (reports.empty() || depots.empty() || hubs.empty()) throw std::runtime_error("showcase requires reports, depots and hub");
        hub = nearest(home, hubs);
        std::sort(reports.begin(), reports.end(), [this](Cell a, Cell b) { return distance2(a, home) < distance2(b, home); });
        float length = std::sqrt(static_cast<float>(distance2(home, hub)));
        int steps = static_cast<int>(std::ceil(length / 8));
        for (int i = 1; i <= steps; i++) {
            Cell ideal = {home.x + (hub.x-home.x)*i/steps, home.y + (hub.y-home.y)*i/steps};
            Cell selected = ideal; int best = 100000;
            for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++) {
                Cell p = {ideal.x+dx, ideal.y+dy};
                if (buildable(p) && distance2(p, ideal) < best) { selected = p; best = distance2(p, ideal); }
            }
            if (best == 100000) throw std::runtime_error("no relay location near public route");
            relays.push_back(selected);
        }
        int best = 100000;
        for (const auto& candidate : map.at("crossings")) if (candidate.at("kind") == 2) {
            Cell bank = {candidate.at("fromX"), candidate.at("fromY")};
            Cell other = {candidate.at("toX"), candidate.at("toY")};
            int cost = std::min(distance2(home, bank), distance2(home, other));
            if (cost < best) { crossing = candidate; best = cost; }
        }
    }
    void frame() {
        int tick = client.frame().at("tick");
        if (tick % 10 != 0) return;
        int indices[] = {0, 0, 0};
        for (const auto& unit : client.frame().at("units")) {
            int role = unit.at("role"), index = indices[role]++;
            if (unit.at("edgeCompleteTick").get<int>() > tick) continue;
            std::string task = unit.at("task");
            if (task == "setupStation" || task == "buildBridge" || task == "buildRelay" || task == "decode" ||
                task == "pickup" || task == "loadMsg" || task == "deliverMsg" || task == "deliverMaterials") continue;
            if (role == 0) communicator(unit, index, tick);
            else if (role == 1) engineer(unit, index, tick);
            else transporter(unit, index, tick);
        }
    }
};
inline int run(int style) {
    try {
        tsr::Client client;
        Policy policy(client, style);
        while (client.getframeinfo()) { policy.frame(); client.submit(); }
        return 0;
    } catch (const std::exception& error) { std::cerr << error.what() << std::endl; return 2; }
}
}

int main() { return showcase::run(1); }
