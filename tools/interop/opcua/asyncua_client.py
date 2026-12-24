"""asyncua (3.x) as an independent OPC UA client against RobotWin's server: Basic256Sha256, a named user, read, write and a subscription."""
import asyncio
import sys

from asyncua import Client, ua
from asyncua.crypto.security_policies import SecurityPolicyBasic256Sha256


class Changes:
    def __init__(self):
        self.seen = asyncio.Queue()

    def datachange_notification(self, node, val, data):
        self.seen.put_nowait(val)


async def main():
    url, cert, key, server_cert, mode = sys.argv[1:6]
    client = Client(url, timeout=10)
    client.application_uri = "urn:asyncua:interop"
    m = ua.MessageSecurityMode.SignAndEncrypt if mode == "enc" else ua.MessageSecurityMode.Sign
    await client.set_security(SecurityPolicyBasic256Sha256, cert, key, server_certificate=server_cert, mode=m)
    client.set_user("operator")
    client.set_password("op-pass")
    async with client:
        node = client.get_node(ua.NodeId.from_string("ns=1;s=PLC1.SPEED"))
        print("read", await node.read_value(), flush=True)
        await node.write_value(3.5, ua.VariantType.Double)
        print("read2", await node.read_value(), flush=True)
        changes = Changes()
        subscription = await client.create_subscription(50, changes)
        await subscription.subscribe_data_change(node)
        told = [await asyncio.wait_for(changes.seen.get(), 10)]
        for v in (4.5, 5.5):
            await node.write_value(v, ua.VariantType.Double)
            told.append(await asyncio.wait_for(changes.seen.get(), 10))
        await subscription.delete()
        print("told", *told, flush=True)
        endpoints = await client.get_endpoints()
        print("endpoints", ",".join(f"{e.SecurityPolicyUri.split('#')[-1]}:{e.SecurityMode.name}" for e in endpoints), flush=True)
    print("OK", flush=True)


asyncio.run(main())
