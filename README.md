# Building engine: reading the page

Part of the [Building Intelligence Engine](https://github.com/AntonGjoka-coder/building-intelligence-engine), which runs every service together (Docker Compose, the
end-to-end tests and the shared contracts). This repository holds the services of one stage of reading a plan. Each
is still its own project, tests and container, called by the Platform over HTTP; they share only this repository.

| Service | Folder | Port (local) | Does |
| --- | --- | --- | --- |
| [Documents](documents/) | `documents/` | 5101 | stores PDFs, and pictures of plans whose walls it traces, and serves each page as vector-page v1 |
| [Scale](scale/) | `scale/` | 5105 | reads the page's scale (scale-resolution v1) |

```bash
dotnet test BuildingEngine.Documents.slnx
dotnet run --project documents/src/BuildingEngine.Documents   # http://localhost:5101
dotnet run --project scale/src/BuildingEngine.Scale   # http://localhost:5105
docker build -f documents/Dockerfile -t building-engine-documents .
docker build -f scale/Dockerfile -t building-engine-scale .
```

`contracts/` holds copies of the contracts these services use and `tests/fixtures/plans` the sample plans their
tests read.

## Pictures of plans

`POST /api/v1/documents` also takes a JPEG or PNG seen straight from above whose walls are filled in one dark or grey
colour, such as a sales rendering, with `areaM2` (total, walls and balconies included) or `widthM` (outer width). Walls,
doors, windows and balconies are traced from the pixels, without an AI model, and drawn as a page at 1:100 (`scaleRatio`),
so later steps read it like any plan. Not read: room names except balconies, furniture, slanted walls, walls drawn only
as lines, and doors with no wall beside them. Measures are approximate; an architect checks them.
