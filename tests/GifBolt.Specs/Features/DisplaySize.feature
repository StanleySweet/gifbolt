Feature: Rendering at the size the GIF is displayed

  A GIF shown smaller than its own size is decoded at the displayed size; shown as large as it is or
  larger, it keeps its own size (the UI framework enlarges on draw).

  Scenario Outline: The decode size follows the display size
    Given a controller with the large GIF and decode-ahead
    When I decode frame 1 for a display of <displayWidth> x <displayHeight>
    Then the decoded frame is <width> x <height>

    Examples:
      | displayWidth | displayHeight | width | height |
      | 100          | 100           | 100   | 100    |
      | 250          | 40            | 250   | 40     |
      | 500          | 500           | 500   | 500    |
      | 900          | 700           | 500   | 500    |
      | 100          | 800           | 100   | 500    |
      | 0            | 0             | 500   | 500    |

  Scenario: An explicit scaling filter keeps its own behavior
    Given a controller with the large GIF and decode-ahead
    When I set the controller scaling filter to Bilinear
    And I decode frame 1 for a display of 900 x 700
    Then the decoded frame is 900 x 700

  Scenario: Playing at the displayed size gives the same pixels as a direct scaled decode, also after a resize
    Given a controller with the large GIF and decode-ahead
    When the controller plays three frames at a display of 100 x 100
    And the display changes to 60 x 60 and it plays three frames
    Then every frame played is the area average of the full frame at the size it was played at

  Scenario Outline: The fitted size for an image box
    When the <stretch> image box is <boxWidth> x <boxHeight> for a 500 x 400 GIF
    Then the fitted size is <width> x <height>

    Examples:
      | stretch       | boxWidth | boxHeight | width | height |
      | None          | 100      | 100       | 500   | 400    |
      | Uniform       | 100      | 100       | 100   | 80     |
      | Uniform       | 1000     | 1000      | 500   | 400    |
      | Uniform       | 460      | 460       | 500   | 400    |
      | Uniform       | 250      | 1000      | 250   | 200    |
      | UniformToFill | 100      | 100       | 125   | 100    |
      | UniformToFill | 250      | 1000      | 500   | 400    |
      | Fill          | 100      | 100       | 100   | 100    |
      | Fill          | 1000     | 100       | 500   | 100    |
      | Fill          | 0        | 0         | 500   | 400    |
      | Uniform       | 100      | 0         | 500   | 400    |

  Scenario Outline: Only a meaningful change rebuilds the bitmap
    Then going from <fromWidth> x <fromHeight> to <toWidth> x <toHeight> is a meaningful change: <meaningful>

    Examples:
      | fromWidth | fromHeight | toWidth | toHeight | meaningful |
      | 100       | 100        | 100     | 100      | false      |
      | 100       | 100        | 120     | 124      | false      |
      | 100       | 100        | 130     | 100      | true       |
      | 100       | 100        | 70      | 100      | true       |
      | 100       | 100        | 80      | 80       | false      |
