"""TAMU Gateway vision models, using streamed Chat Completions."""

from __future__ import annotations

from ..commands import NORM1000
from ..config import Config, tamu_model
from .base import ProviderError
from .openai_compatible import OpenAICompatibleProvider


class TAMUProvider(OpenAICompatibleProvider):
    vendor = "tamu"

    def __init__(self, model: str, config: Config):
        super().__init__(tamu_model(model), config.api_key(self.vendor), config.base_url(self.vendor))
        self.coordinate_space = NORM1000

    def headers(self) -> dict[str, str]:
        if not self._key:
            raise ProviderError("No TAMU Gateway API key (set TAMU_API_KEY)")
        if not all(33 <= ord(char) <= 126 for char in self._key):
            raise ProviderError("Invalid TAMU_API_KEY. Use just the key without spaces or line breaks.")
        return super().headers()


def create(model: str, config: Config) -> TAMUProvider:
    return TAMUProvider(model, config)
