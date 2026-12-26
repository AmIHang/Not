# Project templates

What the designer creates a new project from, with placeholders such as `__Name__` (see `ProjectScaffolder` in the
designer):

- `Application`: a project that is hosted, with a model and a web host with its client.
- `Module`: layers that other projects build on, never hosted; its model project only builds them to check them.

They belong to the framework version, so a project made for a release gets that release's templates, whichever
designer creates it.
