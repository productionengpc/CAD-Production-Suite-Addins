"""Controller Profile Registry — allows adding new controllers without rewriting app code."""

from __future__ import annotations

from typing import Dict, List, Optional

from .base import ControllerProfile
from .fanuc import FANUC_ISO_PROFILE
from .haas import HAAS_NGC_PROFILE
from .pathpilot import TORMACH_1100MX_PROFILE


class ControllerRegistry:
    def __init__(self) -> None:
        self._profiles: Dict[str, ControllerProfile] = {}

    def register(self, profile: ControllerProfile) -> None:
        self._profiles[profile.id] = profile

    def get(self, profile_id: str) -> ControllerProfile:
        if profile_id in self._profiles:
            return self._profiles[profile_id]
        # Safe fallback to primary Fanuc ISO if unknown ID stored in old settings
        if "fanuc_iso" in self._profiles:
            return self._profiles["fanuc_iso"]
        return next(iter(self._profiles.values()))

    def list_all(self) -> List[ControllerProfile]:
        return list(self._profiles.values())

    def ids(self) -> List[str]:
        return list(self._profiles.keys())


_DEFAULT_REGISTRY: Optional[ControllerRegistry] = None


def get_default_registry() -> ControllerRegistry:
    global _DEFAULT_REGISTRY
    if _DEFAULT_REGISTRY is None:
        reg = ControllerRegistry()
        reg.register(FANUC_ISO_PROFILE)
        reg.register(HAAS_NGC_PROFILE)
        reg.register(TORMACH_1100MX_PROFILE)
        _DEFAULT_REGISTRY = reg
    return _DEFAULT_REGISTRY
