package cn.salasasa.gate;

import com.google.gson.JsonParser;
import java.util.List;
import java.util.UUID;
import org.junit.jupiter.api.Test;
import static org.junit.jupiter.api.Assertions.*;

class GateApiTest {
    private GateApi.Decision parse(String json) {
        return GateApi.decision(JsonParser.parseString(json).getAsJsonObject());
    }

    @Test void onlyExplicitApproval() {
        assertEquals(GateApi.State.ALLOW, parse("{\"allow\":true}").state());
        for (String invalid : List.of("{}", "{\"allow\":\"true\"}", "{\"allow\":1}",
                "{\"allow\":true,\"code\":\"ABCDEF123456\"}", "{\"allow\":false,\"code\":\"junk\"}"))
            assertEquals(GateApi.State.UNAVAILABLE, parse(invalid).state());
    }
    @Test void bindingCodeAndRedaction() {
        var answer = parse("{\"allow\":false,\"code\":\"ABCD1234EF56\"}");
        assertEquals(GateApi.State.BIND, answer.state());
        assertEquals("ABCD1234EF56", answer.code());
        assertFalse(answer.toString().contains(answer.code()));
    }
    @Test void denied() {
        for (var reason : List.of("qq_required", "not_registered", "banned", "platform_restricted")) {
            var decision = parse("{\"allow\":false,\"reason\":\"" + reason + "\"}");
            assertEquals(reason, decision.state().name().toLowerCase(java.util.Locale.ROOT));
        }
        assertEquals(GateApi.State.REVOKED, parse("{\"allow\":false}").state());
    }
    @Test void onlyRevokePlayersReportedByThisServer() {
        UUID player = UUID.randomUUID(), other = UUID.randomUUID();
        var reply = JsonParser.parseString("""
            {"revoke":["%s","%s"],"reasons":{"%s":"banned"}}
            """.formatted(player,other,player)).getAsJsonObject();
        var revoked = GateApi.revocations(reply, List.of(player));
        assertEquals(1, revoked.size());
        assertEquals(GateApi.State.BANNED, revoked.get(player));
        assertThrows(IllegalArgumentException.class, () ->
            GateApi.revocations(JsonParser.parseString("{}").getAsJsonObject(), List.of(player)));
    }
    @Test void requiresConfiguredService() {
        assertThrows(IllegalStateException.class, () -> new GateApi(GateApi.DEFAULT_URL, null));
        for (String uri : List.of("http://example.org/", "https://example.org/foo", "https://example.org/?x=1"))
            assertThrows(IllegalArgumentException.class, () -> new GateApi(uri, "a".repeat(64)));
    }
}
