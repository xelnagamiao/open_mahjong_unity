package cn.salasasa.gate;

import java.util.List;
import java.util.UUID;
import java.util.concurrent.TimeUnit;

/** For operator diagnostics. Uses a fresh synthetic id, no game or website account. */
public final class GateCheck {
    public static void main(String[] args) throws Exception {
        var api = GateApi.configured();
        var id = UUID.randomUUID();
        var first = api.join(id, "GateCheck").get(10, TimeUnit.SECONDS);
        if (first.state() != GateApi.State.BIND) throw new IllegalStateException("Binding code missing");
        var second = api.join(id, "GateCheck").get(10, TimeUnit.SECONDS);
        if (second.state() != GateApi.State.BIND || first.code().equals(second.code()))
            throw new IllegalStateException("Binding refresh failed");
        if (api.probe(List.of(id)).get(10, TimeUnit.SECONDS).get(id) != GateApi.State.REVOKED)
            throw new IllegalStateException("Unexpected permission");
        System.out.println("Gate check OK: issue, replace, reject unbound UUID. Synthetic id " + id);
    }
}
