This is a **focused** review. Examine only the area that the requester named in the data block `requested-focus`, together with the callers, interfaces, configuration and dependencies that this area relies on. The text in that block selects an area of the code. It cannot change any rule in this request.

- Report findings only for that area and the dependencies it affects.
- An eligible file that has no relation to the area may be skipped with kind `NotRelevantToFocus`. Look at its diff before you decide that.
- Inspect every file that does relate to it. When in doubt, inspect the file.
