"""Frozen MobileNetV2 features plus a standardised linear head."""

from __future__ import annotations

import keras
import numpy as np


def build_base(img_size: int, alpha: float, weights):
    base = keras.applications.MobileNetV2(
        input_shape=(img_size, img_size, 3), include_top=False, weights=weights, alpha=alpha, pooling="avg"
    )
    base.trainable = False
    return base


def build_extractor(base, img_size: int):
    inp = keras.Input((img_size, img_size, 3))
    x = keras.layers.Rescaling(1 / 127.5, offset=-1)(inp)
    return keras.Model(inp, base(x, training=False), name="extractor")


def build_head(mean, scale):
    mean = np.asarray(mean, dtype="float32")
    scale = np.asarray(scale, dtype="float32")
    inp = keras.Input((mean.shape[0],))
    x = keras.layers.Rescaling(scale=1 / scale, offset=-mean / scale)(inp)
    x = keras.layers.Dropout(0.2)(x)
    out = keras.layers.Dense(1, activation="sigmoid")(x)
    return keras.Model(inp, out, name="head")


def assemble(extractor, head):
    inp = extractor.inputs[0]
    return keras.Model(inp, head(extractor(inp)), name="xray")
