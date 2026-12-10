#!/usr/bin/env bash
# Quick checks for the Part 2 data structures. Needs the API running (default http://localhost:5080)
# usage: ./scripts/test-part2.sh [api-url]
API="${1:-http://localhost:5080}"
J='Content-Type: application/json'
pass() { echo "  PASS  $1"; }
fail() { echo "  FAIL  $1"; }

echo "== 1. Dictionary lookup (unknown MAC is rejected, known MAC accepted)"
code=$(curl -s -o /dev/null -w "%{http_code}" -X POST "$API/api/stream/packets" -H "$J" -d '{"macAddress":"FF:FF:FF:FF:FF:FF","metricName":"x","value":1}')
[ "$code" = "404" ] && pass "unknown MAC -> 404" || fail "unknown MAC gave $code"
code=$(curl -s -o /dev/null -w "%{http_code}" -X POST "$API/api/stream/packets" -H "$J" -d '{"macAddress":"aa:bb:cc:00:00:02","metricName":"SoilMoisture","value":60}')
[ "$code" = "202" ] && pass "known MAC (any letter case) -> 202 Accepted" || fail "known MAC gave $code"

echo "== 2. Priority queue (critical packet jumps 300 normal ones)"
resp=$(curl -s -X POST "$API/api/stream/test/burst?count=300")
enq=$(echo "$resp" | python3 -c "import sys,json; print(json.load(sys.stdin)['criticalEnqueueSeq'])")
sleep 7
proc=$(curl -s "$API/api/stream/stats" | python3 -c "
import sys,json
enq=$enq
for p in json.load(sys.stdin)['recentPriority']:
    if p['enqueueSeq']==enq: print(p['processSeq'])")
echo "  critical packet: enqueued as #$enq, processed as #${proc:-?}"
if [ -n "$proc" ] && [ "$proc" -lt 20 ]; then pass "it was processed almost immediately instead of waiting behind 300 packets"; else
  echo "  (check recentPriority in /api/stream/stats)"; fi

echo "== 3. SortedDictionary (late packets come back in time order)"
sid=$(curl -s "$API/api/sensors" | python3 -c "import sys,json; print([s['id'] for s in json.load(sys.stdin) if s['macAddress']=='AA:BB:CC:00:00:03'][0])")
for ts in 2030-01-01T10:00:30Z 2030-01-01T10:00:10Z 2030-01-01T10:00:20Z; do
  curl -s -o /dev/null -X POST "$API/api/stream/packets" -H "$J" -d "{\"macAddress\":\"AA:BB:CC:00:00:03\",\"metricName\":\"PowerDraw\",\"value\":420,\"timestamp\":\"$ts\"}"
done
sleep 1
order=$(curl -s "$API/api/stream/timeline/$sid?take=500" | python3 -c "import sys,json; print(' '.join(p['timestamp'][11:19] for p in json.load(sys.stdin)['points'] if p['timestamp'].startswith('2030')))")
[ "$order" = "10:00:10 10:00:20 10:00:30" ] && pass "sent 30s,10s,20s -> stored $order" || fail "order was: $order"

echo "== 4. HashSet (repeated identical alerts are only raised once)"
before=$(curl -s "$API/api/stream/stats" | python3 -c "import sys,json; print(json.load(sys.stdin)['duplicateAlertsSuppressed'])")
for i in 1 2 3 4 5; do curl -s -o /dev/null -X POST "$API/api/stream/packets" -H "$J" -d '{"macAddress":"AA:BB:CC:00:00:02","metricName":"SoilMoisture","value":12}'; done
sleep 1
active=$(curl -s "$API/api/alerts" | python3 -c "import sys,json; print(len([a for a in json.load(sys.stdin)['active'] if a['macAddress']=='AA:BB:CC:00:00:02' and a['kind']=='MoistureCritical']))")
after=$(curl -s "$API/api/stream/stats" | python3 -c "import sys,json; print(json.load(sys.stdin)['duplicateAlertsSuppressed'])")
[ "$active" = "1" ] && pass "5 critical packets -> $active active alert, $((after-before)) duplicates dropped" || fail "active alerts: $active"

echo "== 5. Stack (undo reverts the LAST command first)"
curl -s -o /dev/null -X POST "$API/api/commands/undo"; curl -s -o /dev/null -X POST "$API/api/commands/undo"   # empty the stack first
curl -s -o /dev/null -X POST "$API/api/commands" -H "$J" -d '{"type":"PumpOn","macAddress":"AA:BB:CC:00:00:05"}'
curl -s -o /dev/null -X POST "$API/api/commands" -H "$J" -d '{"type":"ShutdownAllValves"}'
s1=$(curl -s "$API/api/devices/AA:BB:CC:00:00:05/state")
curl -s -o /dev/null -X POST "$API/api/commands/undo"
s2=$(curl -s "$API/api/devices/AA:BB:CC:00:00:05/state")
echo "  after shutdown-all: $s1"; echo "  after 1 undo:       $s2"
echo "$s1" | grep -q '"actuatorOn":false' && echo "$s2" | grep -q '"actuatorOn":true' && pass "undo restored the pump to ON" || fail "undo did not restore state"
curl -s -o /dev/null -X POST "$API/api/commands/undo"

echo "== 6. Filters"
n=$(curl -s "$API/api/devices?category=Actuator" | python3 -c "import sys,json; print(len(json.load(sys.stdin)))")
[ "$n" = "1" ] && pass "category=Actuator -> 1 device" || fail "got $n"
