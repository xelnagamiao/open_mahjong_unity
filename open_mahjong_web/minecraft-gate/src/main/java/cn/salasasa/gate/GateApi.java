package cn.salasasa.gate;

import com.google.gson.Gson;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.net.URI;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.time.Duration;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.CompletableFuture;

final class GateApi {
    static final String DEFAULT_URL = "https://salasasa.cn/api/minecraft/";
    private static final Gson JSON = new Gson();
    private final HttpClient http = HttpClient.newBuilder().connectTimeout(Duration.ofSeconds(3)).build();
    private final String key;
    private final URI endpoint;

    record Join(UUID uuid, String name) {}
    record Heartbeat(List<UUID> players) {}
    enum State {
        ALLOW, BIND, NOT_REGISTERED, QQ_REQUIRED, BANNED, PLATFORM_RESTRICTED, REVOKED, UNAVAILABLE;

        static State denied(String reason) {
            return switch (reason) {
                case "not_registered" -> NOT_REGISTERED;
                case "qq_required" -> QQ_REQUIRED;
                case "banned" -> BANNED;
                case "platform_restricted" -> PLATFORM_RESTRICTED;
                default -> REVOKED;
            };
        }
    }
    record Decision(State state, String code) {
        Decision(State state) { this(state, ""); }
        @Override public String toString() { return state.name(); }
    }

    GateApi(String base, String key) {
        if (key == null || !key.matches("[A-Za-z0-9_-]{32,128}"))
            throw new IllegalStateException("Configure SALASASA_MC_KEY for this dedicated server");
        endpoint = URI.create(base);
        if (!"https".equals(endpoint.getScheme()) || endpoint.getHost() == null ||
            !endpoint.getPath().endsWith("/") || endpoint.getUserInfo() != null ||
            endpoint.getQuery() != null || endpoint.getFragment() != null)
            throw new IllegalArgumentException("SALASASA_MC_URL must be an HTTPS base URL ending in /");
        this.key = key;
    }

    static GateApi configured() {
        String secret = System.getenv("SALASASA_MC_KEY");
        if (secret == null || secret.isBlank()) {
            try {
                var file = java.nio.file.Path.of(System.getenv().getOrDefault(
                    "SALASASA_MC_KEY_FILE", "config/salasasa-gate.key"));
                secret = java.nio.file.Files.readString(file).strip();
            } catch (java.io.IOException ignored) {
                throw new IllegalStateException("Configure SALASASA_MC_KEY or a private Gate key file");
            }
        }
        return new GateApi(System.getenv().getOrDefault("SALASASA_MC_URL", DEFAULT_URL), secret);
    }

    CompletableFuture<Decision> join(UUID id, String name) {
        return post("join", new Join(id, name)).thenApply(GateApi::decision);
    }

    CompletableFuture<Map<UUID, State>> probe(List<UUID> players) {
        return post("heartbeat", Map.of("players", players, "probe", true))
                .thenApply(r -> revocations(r, players));
    }

    CompletableFuture<Map<UUID, State>> heartbeat(List<UUID> players) {
        return post("heartbeat", new Heartbeat(players)).thenApply(r -> revocations(r, players));
    }

    private CompletableFuture<JsonObject> post(String path, Object payload) {
        var request = HttpRequest.newBuilder(endpoint.resolve(path))
            .timeout(Duration.ofSeconds(6)).header("Content-Type", "application/json")
            .header("Authorization", "Bearer " + key)
            .POST(HttpRequest.BodyPublishers.ofString(JSON.toJson(payload))).build();
        return http.sendAsync(request, HttpResponse.BodyHandlers.ofString()).thenApply(response -> {
            if (response.statusCode() != 200)
                throw new IllegalStateException("Gate HTTP " + response.statusCode());
            return JsonParser.parseString(response.body()).getAsJsonObject();
        });
    }

    private static String string(JsonObject obj, String key) {
        var v = obj.get(key);
        return v != null && v.isJsonPrimitive() && v.getAsJsonPrimitive().isString() ? v.getAsString() : "";
    }

    static Decision decision(JsonObject obj) {
        var allow = obj.get("allow");
        if (allow == null || !allow.isJsonPrimitive() || !allow.getAsJsonPrimitive().isBoolean())
            return new Decision(State.UNAVAILABLE);
        if (allow.getAsBoolean())
            return new Decision(obj.has("code") || obj.has("reason") ? State.UNAVAILABLE : State.ALLOW);
        if (obj.has("code")) {
            String code = string(obj, "code");
            return code.matches("[A-F0-9]{12}") ? new Decision(State.BIND, code) : new Decision(State.UNAVAILABLE);
        }
        return new Decision(State.denied(string(obj, "reason")));
    }

    static Map<UUID, State> revocations(JsonObject obj, List<UUID> sent) {
        Map<UUID, State> result = new HashMap<>();
        var reasons = obj.has("reasons") ? obj.getAsJsonObject("reasons") : new JsonObject();
        if (!obj.has("revoke") || !obj.get("revoke").isJsonArray())
            throw new IllegalArgumentException("Missing heartbeat decision");
        for (var entry : obj.getAsJsonArray("revoke")) {
            var id = UUID.fromString(entry.getAsString());
            if (sent.contains(id)) result.put(id, State.denied(string(reasons, id.toString())));
        }
        return Map.copyOf(result);
    }
}
