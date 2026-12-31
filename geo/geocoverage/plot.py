"""One map that reads without colour: grey shades, hatching and black triangles."""
import matplotlib.pyplot as plt
from matplotlib.lines import Line2D
from matplotlib.patches import Patch

SHADES = ["#ffffff", "#dddddd", "#bbbbbb", "#909090"]


def draw_map(covered, sites, far_km):
    """covered is the result of core.coverage(); covered and sites share a projected CRS."""
    fig, ax = plt.subplots(figsize=(11, 8), dpi=110)
    distance, far = covered["distance_km"], covered["far"]
    classes = [
        (distance <= 10, "10 km or less"),
        ((distance > 10) & (distance <= 20), "10 to 20 km"),
        ((distance > 20) & ~far, f"20 to {far_km} km"),
        (far, f"more than {far_km} km (hatched ///)"),
    ]
    handles = []
    for number, (rows, label) in enumerate(classes):
        style = {"facecolor": SHADES[number], "edgecolor": "#333333", "linewidth": 0.3}
        if number == len(classes) - 1:
            style["hatch"] = "///"
        covered[rows].plot(ax=ax, **style)
        handles.append(Patch(label=label, **style))
    ax.scatter(sites.geometry.x, sites.geometry.y, marker="^", s=45, color="black", edgecolor="white", linewidth=0.6, zorder=3)
    handles.append(Line2D([], [], marker="^", linestyle="none", color="black", markersize=8, label="synthetic collection points"))
    ax.legend(handles=handles, loc="upper right", title="Straight-line distance to the nearest point",
              handlelength=3, handleheight=1.8, framealpha=1)
    ax.set_title("São Paulo state: distance to the nearest synthetic collection point")
    ax.text(0, 0, "Boundaries: IBGE via HDX, CC BY-IGO", transform=ax.transAxes, fontsize=8)
    ax.set_aspect("equal")
    ax.set_axis_off()
    fig.tight_layout()
    return fig
