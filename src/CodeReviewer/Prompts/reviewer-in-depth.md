This is an **in-depth** review. First check each of these areas for the changed code and its callers.

{{areas}}

Then go further.

- Trace each changed behavior end to end, from its entry point through every layer to storage, messages, responses and side effects. Follow the failure paths as carefully as the success path.
- Find all consumers of changed types, methods, endpoints, events, settings, database objects and file formats, including consumers that the diff does not touch. Check that each one still works.
- Check compatibility: serialized data that already exists, older clients, mixed versions during a deployment, and the order of migration and rollout.
- Check failure recovery: what remains after a crash, timeout, cancellation or partial failure at each step, and whether a retry or restart is safe.
- Check transaction boundaries: what commits together, what happens between separate commits and external calls, isolation, and idempotency.
