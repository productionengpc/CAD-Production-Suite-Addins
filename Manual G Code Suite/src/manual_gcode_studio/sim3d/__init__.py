"""Interpreted 3D milling and turning stock-removal engine."""

from .stock_sim import (
    StockRemoval3DWidget,
    StockRemovalSummary,
    compute_lathe_stock_profile,
    compute_mill_stock_heightfield,
)

__all__ = [
    "StockRemoval3DWidget",
    "StockRemovalSummary",
    "compute_lathe_stock_profile",
    "compute_mill_stock_heightfield",
]
